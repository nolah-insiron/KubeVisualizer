using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using k8s.Exceptions;
using KubeVisualizer.Api.Kubernetes;
using Microsoft.Extensions.Logging.Abstractions;

namespace KubeVisualizer.Api.Tests;

/// <summary>
/// Kubeconfig lookup off-cluster. Environment variables are passed in as a dictionary, so
/// nothing here touches the test process's real environment or ~/.kube/config.
/// </summary>
public sealed class KubeClientFactoryTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("kubevis-kubeconfig-");

    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public void KUBECONFIG_file_is_used()
    {
        var file = Kubeconfig("dev.yaml", context: "dev", server: "https://dev.example.test:6443");

        var config = Build(new() { ["KUBECONFIG"] = file });

        Assert.Equal("https://dev.example.test:6443", config.Host);
        Assert.Equal("dev", config.CurrentContext);
    }

    /// <summary>start.ps1 --admin must keep working while a KUBECONFIG is set in the shell.</summary>
    [Fact]
    public void KUBEVIS_KUBECONFIG_takes_precedence_over_KUBECONFIG()
    {
        var admin = Kubeconfig("admin.conf", context: "admin", server: "https://admin.example.test:6443");
        var dev = Kubeconfig("dev.yaml", context: "dev", server: "https://dev.example.test:6443");

        var config = Build(new() { ["KUBEVIS_KUBECONFIG"] = admin, ["KUBECONFIG"] = dev });

        Assert.Equal("https://admin.example.test:6443", config.Host);
    }

    /// <summary>
    /// kubectl merges the listed files: the first file to set a value wins, so the
    /// current-context of the first file can name a context defined in a later one.
    /// </summary>
    [Fact]
    public void KUBECONFIG_list_is_merged_with_the_first_file_winning()
    {
        var first = Kubeconfig("first.yaml", context: "first", server: "https://first.example.test:6443", currentContext: "second");
        var second = Kubeconfig("second.yaml", context: "second", server: "https://second.example.test:6443", currentContext: "first");

        var config = Build(new() { ["KUBECONFIG"] = List(first, second) });

        Assert.Equal("second", config.CurrentContext);
        Assert.Equal("https://second.example.test:6443", config.Host);
    }

    /// <summary>
    /// Like kubectl: a relative certificate path is relative to the file that contains it,
    /// even when that is not the first file of the merge.
    /// </summary>
    [Fact]
    public void Relative_certificate_paths_in_a_merged_KUBECONFIG_resolve_per_file()
    {
        var first = Kubeconfig(Path.Combine("a", "config"), context: "first", server: "https://first.example.test:6443", currentContext: "second");
        var second = Kubeconfig(Path.Combine("b", "config"), context: "second", server: "https://second.example.test:6443", certificateAuthority: "ca.crt");
        using var ca = SelfSignedCertificate("CN=second-ca");
        File.WriteAllText(Path.Combine(_dir.FullName, "b", "ca.crt"), ca.ExportCertificatePem());

        var config = Build(new() { ["KUBECONFIG"] = List(first, second) });

        Assert.Equal("https://second.example.test:6443", config.Host);
        Assert.False(config.SkipTlsVerify);
        Assert.Equal("CN=second-ca", Assert.Single(config.SslCaCerts).Subject);
    }

    [Fact]
    public void KUBECONFIG_entries_that_do_not_exist_are_skipped()
    {
        var dev = Kubeconfig("dev.yaml", context: "dev", server: "https://dev.example.test:6443");
        var missing = Path.Combine(_dir.FullName, "missing.yaml");

        var config = Build(new() { ["KUBECONFIG"] = List(missing, "", dev) });

        Assert.Equal("https://dev.example.test:6443", config.Host);
    }

    [Fact]
    public void KUBECONFIG_with_no_existing_file_fails_naming_the_variable()
    {
        var missing = Path.Combine(_dir.FullName, "missing.yaml");

        var error = Assert.Throws<KubeConfigException>(() => Build(new() { ["KUBECONFIG"] = missing }));

        Assert.Contains("KUBECONFIG", error.Message);
        Assert.Contains(missing, error.Message);
    }

    /// <summary>start.ps1 --remote: only the host changes, scheme and port stay.</summary>
    [Fact]
    public void KUBEVIS_REMOTE_swaps_only_the_host_and_skips_TLS_verification()
    {
        var admin = Kubeconfig("admin.conf", context: "admin", server: "https://10.0.0.5:6443", skipTlsVerify: false);

        var config = Build(new() { ["KUBEVIS_KUBECONFIG"] = admin, ["KUBEVIS_REMOTE"] = " k8s.example.test " });

        Assert.Equal("https://k8s.example.test:6443", config.Host);
        Assert.True(config.SkipTlsVerify);
    }

    [Fact]
    public void KUBEVIS_REMOTE_also_applies_to_a_KUBECONFIG_file()
    {
        var dev = Kubeconfig("dev.yaml", context: "dev", server: "https://10.0.0.5:6443");

        var config = Build(new() { ["KUBECONFIG"] = dev, ["KUBEVIS_REMOTE"] = "k8s.example.test" });

        Assert.Equal("https://k8s.example.test:6443", config.Host);
    }

    private static k8s.KubernetesClientConfiguration Build(Dictionary<string, string> env) =>
        KubeClientFactory.BuildConfig(name => env.GetValueOrDefault(name), NullLogger.Instance);

    private static string List(params string[] paths) => string.Join(Path.PathSeparator, paths);

    private static X509Certificate2 SelfSignedCertificate(string subject)
    {
        using var key = ECDsa.Create();
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    /// <summary>
    /// A kubeconfig with one cluster, context and user, all named <paramref name="context"/>.
    /// TLS verification is skipped unless a <paramref name="certificateAuthority"/> path is given.
    /// </summary>
    private string Kubeconfig(
        string fileName,
        string context,
        string server,
        string? currentContext = null,
        bool skipTlsVerify = true,
        string? certificateAuthority = null)
    {
        var path = Path.Combine(_dir.FullName, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tls = certificateAuthority is null
            ? $"insecure-skip-tls-verify: {(skipTlsVerify ? "true" : "false")}"
            : $"certificate-authority: {certificateAuthority}";
        File.WriteAllText(path, $"""
            apiVersion: v1
            kind: Config
            current-context: {currentContext ?? context}
            clusters:
            - name: {context}
              cluster:
                server: {server}
                {tls}
            contexts:
            - name: {context}
              context:
                cluster: {context}
                user: {context}
            users:
            - name: {context}
              user:
                token: {context}-token
            """);
        return path;
    }
}
