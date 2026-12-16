using System.Net;
using System.Text;
using System.Text.Json;
using k8s;
using KubeVisualizer.Api.Endpoints;
using KubeVisualizer.Api.Features;
using KubeVisualizer.Api.Graph;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace KubeVisualizer.Api.Tests;

/// <summary>
/// The <c>Features:SecretReveal</c> flag. The endpoint tests run the real endpoint mapping
/// on a loopback Kestrel, with a Kubernetes client whose HTTP calls end in a recording
/// handler, so they also prove what the app asks the cluster for. Auth is left out on
/// purpose: these tests are about the flag alone.
/// </summary>
public sealed class SecretRevealTests
{
    private const string RevealPath = "/api/resources/secret/shop/db/reveal";

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("false", false)]
    [InlineData("False", false)]
    [InlineData("yes", false)]
    [InlineData("1", false)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData(" true ", true)]
    public void SecretReveal_is_on_only_when_set_to_true(string? value, bool expected)
    {
        var settings = new Dictionary<string, string?>();
        if (value is not null) settings["Features:SecretReveal"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        Assert.Equal(expected, FeatureFlags.FromConfiguration(configuration).SecretReveal);
    }

    [Fact]
    public async Task Reveal_off_answers_404_without_reading_the_secret()
    {
        var kube = new RecordingKubeApi();
        await using var server = await TestServer.StartAsync(new FeatureFlags(SecretReveal: false), kube);

        using var response = await server.Http.GetAsync(RevealPath, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(kube.Requests);
    }

    [Fact]
    public async Task Reveal_on_returns_the_decoded_values_read_live_from_the_cluster()
    {
        var kube = new RecordingKubeApi();
        await using var server = await TestServer.StartAsync(new FeatureFlags(SecretReveal: true), kube);

        using var response = await server.Http.GetAsync(RevealPath, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("hunter2", body.RootElement.GetProperty("keys").GetProperty("password").GetString());
        Assert.Equal(["/api/v1/namespaces/shop/secrets/db"], kube.Requests);
    }

    /// <summary>
    /// #54: a keystore or DER certificate used to come back as U+FFFD replacement
    /// characters - garbage that looks like the real value when copied.
    /// </summary>
    [Fact]
    public async Task Reveal_returns_values_that_are_not_text_as_base64_and_says_so()
    {
        // 0x30 0x82 0xFF: the start of a DER structure, not valid UTF-8.
        var kube = new RecordingKubeApi { Data = """{ "password": "aHVudGVyMg==", "keystore.p12": "MIL/" }""" };
        await using var server = await TestServer.StartAsync(new FeatureFlags(SecretReveal: true), kube);

        var json = await server.Http.GetStringAsync(RevealPath, TestContext.Current.CancellationToken);

        using var body = JsonDocument.Parse(json);
        var keys = body.RootElement.GetProperty("keys");
        Assert.Equal("hunter2", keys.GetProperty("password").GetString());
        Assert.Equal("MIL/", keys.GetProperty("keystore.p12").GetString());
        Assert.Equal(["keystore.p12"], body.RootElement.GetProperty("binaryKeys").EnumerateArray().Select(k => k.GetString()));
    }

    [Fact]
    public void Text_values_are_not_listed_as_binary()
    {
        var values = ClusterEndpoints.DecodeSecretData(new Dictionary<string, byte[]>
        {
            ["plain"] = "hunter2"u8.ToArray(),
            ["unicode"] = "jelszó ✓"u8.ToArray(),
            ["empty"] = [],
        });

        Assert.Equal("jelszó ✓", values.Keys["unicode"]);
        Assert.Equal("", values.Keys["empty"]);
        Assert.Empty(values.BinaryKeys);
        Assert.Empty(ClusterEndpoints.DecodeSecretData(null).Keys);
    }

    /// <summary>#54: only a 404 was handled; every other API error became an unhandled 500.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.NotFound, HttpStatusCode.NotFound)]
    public async Task Reveal_maps_kubernetes_api_errors(HttpStatusCode apiStatus, HttpStatusCode expected)
    {
        var kube = new RecordingKubeApi { Status = apiStatus };
        await using var server = await TestServer.StartAsync(new FeatureFlags(SecretReveal: true), kube);

        using var response = await server.Http.GetAsync(RevealPath, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Reveal_answers_502_when_the_kubernetes_api_is_unreachable()
    {
        var kube = new RecordingKubeApi { Throw = new HttpRequestException("connection refused") };
        await using var server = await TestServer.StartAsync(new FeatureFlags(SecretReveal: true), kube);

        using var response = await server.Http.GetAsync(RevealPath, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Features_endpoint_reports_the_flag(bool secretReveal)
    {
        await using var server = await TestServer.StartAsync(new FeatureFlags(secretReveal), new RecordingKubeApi());

        var json = await server.Http.GetStringAsync("/api/features", TestContext.Current.CancellationToken);

        using var body = JsonDocument.Parse(json);
        Assert.Equal(secretReveal, body.RootElement.GetProperty("secretReveal").GetBoolean());
    }

    private sealed class TestServer : IAsyncDisposable
    {
        private TestServer(WebApplication app, HttpClient http) => (App, Http) = (app, http);

        public WebApplication App { get; }
        public HttpClient Http { get; }

        public static async Task<TestServer> StartAsync(FeatureFlags features, RecordingKubeApi kube)
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Services.AddSingleton<IKubernetes>(
                new k8s.Kubernetes(new KubernetesClientConfiguration { Host = "http://kube.invalid" }, kube));
            builder.Services.AddSingleton<GraphCache>();

            var app = builder.Build();
            app.MapClusterEndpoints(features);
            await app.StartAsync(TestContext.Current.CancellationToken);

            return new TestServer(app, new HttpClient { BaseAddress = new Uri(app.Urls.First()) });
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await App.DisposeAsync();
        }
    }

    /// <summary>
    /// Stands in for the API server: records every path and answers with one Secret, or
    /// with <see cref="Status"/> / by throwing <see cref="Throw"/> when those are set.
    /// </summary>
    private sealed class RecordingKubeApi : DelegatingHandler
    {
        public List<string> Requests { get; } = [];

        /// <summary>The Secret's <c>data</c> (values base64, as the API sends them).</summary>
        public string Data { get; init; } = """{ "password": "aHVudGVyMg==" }""";

        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        public Exception? Throw { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request.RequestUri!.AbsolutePath);
            if (Throw is not null) throw Throw;

            var body = Status == HttpStatusCode.OK
                ? $$"""
                    {
                      "apiVersion": "v1",
                      "kind": "Secret",
                      "metadata": { "name": "db", "namespace": "shop" },
                      "data": {{Data}}
                    }
                    """
                : $$"""{ "kind": "Status", "apiVersion": "v1", "status": "Failure", "code": {{(int)Status}} }""";
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                RequestMessage = request,
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
