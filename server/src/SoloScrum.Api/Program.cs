using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;

var builder = WebApplication.CreateBuilder(args);

// Settings come from environment variables (the same names as the previous version) or appsettings.
var config = AppConfig.FromEnvironment(builder.Configuration);
builder.Services.AddSingleton(config);
builder.Services.AddSingleton<SessionTokens>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient("microsoft", c => c.Timeout = TimeSpan.FromSeconds(15));
// Plain IN (...) lists instead of OPENJSON, so any SQL Server version works (OPENJSON needs compatibility level 130+).
builder.Services.AddDbContext<SoloScrumDbContext>(o => o.UseSqlServer(config.ConnectionString, sql => sql.UseCompatibilityLevel(120)));
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<UserBootstrap>();
SoloScrum.Api.Services.ServiceRegistration.AddFeatureServices(builder.Services);

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
});
builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

var app = builder.Build();

// Bring the database up to date (plain SQL scripts in server/database) before serving.
if (!string.Equals(builder.Configuration["SKIP_DB_MIGRATE"], "true", StringComparison.OrdinalIgnoreCase))
{
    var applied = await SchemaMigrator.ApplyAsync(config.ConnectionString, m => app.Logger.LogInformation("{Message}", m));
    if (applied.Count > 0) app.Logger.LogInformation("Database scripts applied: {Scripts}", string.Join(", ", applied));
}

app.UseForwardedHeaders(new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
});
app.UseMiddleware<ErrorMiddleware>();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "same-origin";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.Headers.CacheControl = "no-store";
    await next(ctx);
});
app.UseMiddleware<SessionMiddleware>();

// The Angular app (built into wwwroot) is served by the same site; every non-API address loads index.html.
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapControllers();
app.MapFallback("/api/{**rest}", () => Results.Json(new { error = "Not found." }, statusCode: 404));
app.MapFallbackToFile("index.html");

app.Run();

/// <summary>For the integration tests.</summary>
public partial class Program;
