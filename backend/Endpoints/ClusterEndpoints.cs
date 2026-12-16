using System.Net;
using System.Text;
using k8s;
using k8s.Autorest;
using KubeVisualizer.Api.Features;
using KubeVisualizer.Api.Graph;

namespace KubeVisualizer.Api.Endpoints;

public static class ClusterEndpoints
{
    /// <summary>Throws on invalid UTF-8 instead of silently replacing bytes with U+FFFD.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static void MapClusterEndpoints(this IEndpointRouteBuilder app, FeatureFlags features)
    {
        app.MapGet("/api/cluster", (GraphCache cache) => Results.Ok(cache.Current));

        // Optional features the UI adapts to (e.g. whether to offer the "Reveal" button).
        app.MapGet("/api/features", () => Results.Ok(features));

        // The only endpoint that ever returns secret values, and only when
        // Features:SecretReveal is on. Off (the default), it is not mapped at all: the path
        // answers 404 and nothing in the app reads a Secret's values from the cluster.
        if (!features.SecretReveal) return;

        // Never included in the graph payload or GraphBuilder output - only reachable via
        // an explicit user action (the "Reveal" button), decoding straight from the live
        // cluster on demand.
        app.MapGet("/api/resources/secret/{ns}/{name}/reveal", async (string ns, string name, IKubernetes client, ILoggerFactory loggers) =>
        {
            try
            {
                var secret = await client.CoreV1.ReadNamespacedSecretAsync(name, ns);
                return Results.Ok(DecodeSecretData(secret.Data));
            }
            catch (HttpOperationException ex) when (ex.Response.StatusCode == HttpStatusCode.NotFound)
            {
                return Results.NotFound();
            }
            catch (HttpOperationException ex) when (ex.Response.StatusCode == HttpStatusCode.Forbidden)
            {
                // The ServiceAccount may not read this Secret (e.g. a narrowed ClusterRole).
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
            catch (Exception ex) when (ex is HttpOperationException or HttpRequestException or TimeoutException)
            {
                loggers.CreateLogger(typeof(ClusterEndpoints).FullName!)
                    .LogWarning(ex, "Reading Secret {Namespace}/{Name} for reveal failed", ns, name);
                return Results.StatusCode(StatusCodes.Status502BadGateway);
            }
        });
    }

    /// <summary>
    /// Text values as they are. A value that is not valid UTF-8 (a keystore, a DER
    /// certificate) is returned base64-encoded and listed in <c>binaryKeys</c>, so the UI
    /// can say so - a garbled string would look like the real value when copied.
    /// </summary>
    internal static SecretValues DecodeSecretData(IDictionary<string, byte[]>? data)
    {
        var keys = new Dictionary<string, string>();
        var binaryKeys = new List<string>();
        foreach (var (key, bytes) in data ?? new Dictionary<string, byte[]>())
        {
            try
            {
                keys[key] = StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                keys[key] = Convert.ToBase64String(bytes);
                binaryKeys.Add(key);
            }
        }
        return new SecretValues(keys, binaryKeys);
    }

    internal sealed record SecretValues(IReadOnlyDictionary<string, string> Keys, IReadOnlyList<string> BinaryKeys);
}
