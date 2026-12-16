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
            builder.Services.AddSingleton<ClusterSnapshot>();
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

    /// <summary>Stands in for the API server: records every path and answers with one Secret.</summary>
    private sealed class RecordingKubeApi : DelegatingHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request.RequestUri!.AbsolutePath);

            const string secret = """
                {
                  "apiVersion": "v1",
                  "kind": "Secret",
                  "metadata": { "name": "db", "namespace": "shop" },
                  "data": { "password": "aHVudGVyMg==" }
                }
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(secret, Encoding.UTF8, "application/json"),
            });
        }
    }
}
