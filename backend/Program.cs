using k8s;
using KubeVisualizer.Api.Auth;
using KubeVisualizer.Api.Endpoints;
using KubeVisualizer.Api.Features;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Hubs;
using KubeVisualizer.Api.Kubernetes;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

// `--healthcheck`: probe the already running instance and exit 0/1. Used by the
// Dockerfile HEALTHCHECK, because the aspnet runtime image ships neither curl nor wget.
if (args.Contains("--healthcheck"))
{
    var baseUrl = (Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://localhost:8080")
        .Split(';')[0].Replace("+", "localhost").Replace("*", "localhost").TrimEnd('/');
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        using var response = await http.GetAsync($"{baseUrl}/healthz/live");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IKubernetes>(sp =>
    KubeClientFactory.Create(sp.GetRequiredService<ILogger<Program>>()));
builder.Services.AddSingleton<ClusterSnapshot>();
builder.Services.AddSingleton<GraphCache>();
builder.Services.AddSingleton<ClusterSyncStatus>();
// Throws on an invalid Health:WatchFailureThreshold, so a typo stops startup with a clear
// message instead of a readiness probe that fails (or never fails) later.
builder.Services.AddSingleton(HealthSettings.FromConfiguration(builder.Configuration));
builder.Services.AddHealthChecks().AddCheck<ClusterSyncHealthCheck>("cluster-sync", tags: ["ready"]);
builder.Services.AddHostedService<ClusterWatchService>();
builder.Services.AddSignalR();
builder.Services.AddAdminAuth();
builder.Services.AddSingleton(FeatureFlags.FromConfiguration(builder.Configuration));

builder.Services.AddCors(options =>
{
    options.AddPolicy("dev", policy => policy
        .WithOrigins("http://localhost:5173")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseCors("dev");
}
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

// Everything mapped below requires the admin session unless it says AllowAnonymous().
// (The static frontend assets above are served before this and stay public.)
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

if (!app.Services.GetRequiredService<AdminToken>().IsConfigured)
{
    app.Logger.LogWarning(
        "No admin token configured: set Auth:Token (env var Auth__Token) to a value of at least {MinLength} characters. " +
        "Until then nobody can log in and every protected endpoint returns 401.",
        AdminToken.MinLength);
}

var features = app.Services.GetRequiredService<FeatureFlags>();
app.Logger.LogInformation(
    features.SecretReveal
        ? "Secret reveal: enabled (Features:SecretReveal=true) - signed-in users can read every Secret the ServiceAccount can read."
        : "Secret reveal: disabled. Set Features:SecretReveal=true (env var Features__SecretReveal) to enable it.");

app.MapAuthEndpoints();
app.MapClusterEndpoints(features);

// Probes, unauthenticated. live = the process answers (restarting the pod would not fix
// an unreachable API server); ready = the graph is loaded and its watches are working.
app.MapHealthChecks("/healthz/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/healthz/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapHub<ClusterHub>("/hubs/cluster");

if (app.Environment.IsDevelopment())
{
    // Debug helpers - never mapped outside Development (the first one hits the live
    // Kubernetes API on every request).
    app.MapGet("/api/debug/namespaces", async (IKubernetes client) =>
    {
        var namespaces = await client.CoreV1.ListNamespaceAsync();
        return Results.Ok(namespaces.Items.Select(n => n.Metadata.Name));
    });

    app.MapGet("/api/debug/counts", (ClusterSnapshot snapshot) => Results.Ok(snapshot.CountsSnapshot()));
}
else
{
    // Unknown /api and /hubs paths are real 404s - without this the SPA fallback below
    // would answer them with index.html and a 200.
    app.MapFallback("/api/{**path}", () => Results.NotFound());
    app.MapFallback("/hubs/{**path}", () => Results.NotFound());
    app.MapFallbackToFile("index.html").AllowAnonymous();
}

app.Run();
return 0;
