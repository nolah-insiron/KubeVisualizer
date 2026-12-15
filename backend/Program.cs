using k8s;
using KubeVisualizer.Api.Endpoints;
using KubeVisualizer.Api.Graph;
using KubeVisualizer.Api.Hubs;
using KubeVisualizer.Api.Kubernetes;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IKubernetes>(sp =>
    KubeClientFactory.Create(sp.GetRequiredService<ILogger<Program>>()));
builder.Services.AddSingleton<ClusterSnapshot>();
builder.Services.AddSingleton<GraphCache>();
builder.Services.AddHostedService<ClusterWatchService>();
builder.Services.AddSignalR();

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

app.MapClusterEndpoints();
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
    app.MapFallbackToFile("index.html");
}

app.Run();
