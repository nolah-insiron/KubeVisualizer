using k8s;
using k8s.Exceptions;
using k8s.KubeConfigModels;

namespace KubeVisualizer.Api.Kubernetes;

/// <summary>
/// Auto-detects whether we're running inside a cluster (ServiceAccount) or on a
/// developer machine (kubeconfig), mirroring what `kubectl` itself would use.
/// </summary>
public static class KubeClientFactory
{
    public static IKubernetes Create(ILogger logger) =>
        new k8s.Kubernetes(BuildConfig(Environment.GetEnvironmentVariable, logger));

    /// <summary>
    /// Off-cluster, the kubeconfig is looked up in this order:
    /// 1. <c>KUBEVIS_KUBECONFIG</c> - one file, set by <c>start.ps1 --admin</c>;
    /// 2. <c>KUBECONFIG</c> - like kubectl: a list of files separated by the OS path list
    ///    separator (';' on Windows, ':' elsewhere), merged with the first file winning,
    ///    and files that don't exist skipped;
    /// 3. <c>~/.kube/config</c>.
    /// <c>KUBEVIS_REMOTE</c> (<c>start.ps1 --remote</c>) then swaps the API server host.
    /// Environment variables are read through <paramref name="env"/> so tests can pass their own.
    /// </summary>
    internal static KubernetesClientConfiguration BuildConfig(Func<string, string?> env, ILogger logger)
    {
        if (KubernetesClientConfiguration.IsInCluster())
        {
            logger.LogInformation("Using in-cluster ServiceAccount configuration");
            return KubernetesClientConfiguration.InClusterConfig();
        }

        KubernetesClientConfiguration config;
        string source;
        if (env("KUBEVIS_KUBECONFIG") is { } explicitPath && !string.IsNullOrWhiteSpace(explicitPath))
        {
            config = KubernetesClientConfiguration.BuildConfigFromConfigFile(explicitPath);
            source = $"KUBEVIS_KUBECONFIG ({explicitPath})";
        }
        else if (env("KUBECONFIG") is { } kubeconfigList && !string.IsNullOrWhiteSpace(kubeconfigList))
        {
            config = FromKubeconfigList(kubeconfigList);
            source = $"KUBECONFIG ({kubeconfigList})";
        }
        else
        {
            config = KubernetesClientConfiguration.BuildConfigFromConfigFile();
            source = KubernetesClientConfiguration.KubeConfigDefaultLocation;
        }

        if (env("KUBEVIS_REMOTE") is { } remote && !string.IsNullOrWhiteSpace(remote))
        {
            // admin.conf usually points at 127.0.0.1 / a private IP; swap in the
            // reachable host but keep the original scheme and port.
            var original = new Uri(config.Host);
            config.Host = new UriBuilder(original) { Host = remote.Trim() }.Uri.ToString().TrimEnd('/');
            // The cluster cert rarely lists the remote name/IP in its SANs.
            config.SkipTlsVerify = true;
            logger.LogWarning(
                "Remote override: {Original} -> {Host} (TLS verification disabled)",
                original, config.Host);
        }

        logger.LogInformation(
            "Using kubeconfig from {Source} (context: {Context}, server: {Server})",
            source, config.CurrentContext, config.Host);
        return config;
    }

    private static KubernetesClientConfiguration FromKubeconfigList(string kubeconfigList)
    {
        var files = kubeconfigList
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(path => new FileInfo(path.Trim('"')))
            .Where(file => file.Exists)
            .ToArray();

        // kubectl would carry on with an empty config and fail later with a vaguer error.
        if (files.Length == 0)
            throw new KubeConfigException($"None of the files listed in KUBECONFIG exist: {kubeconfigList}");

        return files.Length == 1
            ? KubernetesClientConfiguration.BuildConfigFromConfigFile(files[0])
            : KubernetesClientConfiguration.BuildConfigFromConfigObject(Merge(files));
    }

    /// <summary>
    /// kubectl's merge rules: the first file that sets current-context wins, and so does
    /// the first cluster, context and user of each name. (The client library has the same
    /// merge, but only privately, behind BuildDefaultConfig - which falls back to
    /// http://localhost:8080 when it finds no kubeconfig at all.)
    /// </summary>
    private static K8SConfiguration Merge(FileInfo[] files)
    {
        var configs = files.Select(file =>
        {
            var config = KubernetesClientConfiguration.LoadKubeConfig(file, useRelativePaths: true);
            ResolveRelativePaths(config, file.DirectoryName!);
            return config;
        }).ToList();

        return new K8SConfiguration
        {
            ApiVersion = "v1",
            Kind = "Config",
            CurrentContext = configs.Select(c => c.CurrentContext).FirstOrDefault(name => !string.IsNullOrEmpty(name)),
            Clusters = configs.SelectMany(c => c.Clusters ?? []).DistinctBy(c => c.Name).ToList(),
            Contexts = configs.SelectMany(c => c.Contexts ?? []).DistinctBy(c => c.Name).ToList(),
            Users = configs.SelectMany(c => c.Users ?? []).DistinctBy(u => u.Name).ToList(),
        };
    }

    /// <summary>
    /// Relative certificate paths are relative to the file that contains them. One merged
    /// config can only have one base directory, so make them absolute per file first.
    /// </summary>
    private static void ResolveRelativePaths(K8SConfiguration config, string directory)
    {
        string? Absolute(string? path) =>
            string.IsNullOrEmpty(path) || Path.IsPathRooted(path) ? path : Path.GetFullPath(path, directory);

        foreach (var endpoint in (config.Clusters ?? []).Select(c => c.ClusterEndpoint).OfType<ClusterEndpoint>())
            endpoint.CertificateAuthority = Absolute(endpoint.CertificateAuthority);

        foreach (var credentials in (config.Users ?? []).Select(u => u.UserCredentials).OfType<UserCredentials>())
        {
            credentials.ClientCertificate = Absolute(credentials.ClientCertificate);
            credentials.ClientKey = Absolute(credentials.ClientKey);
        }
    }
}
