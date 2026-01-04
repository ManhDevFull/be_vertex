using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using NotifyService.Hubs;
using NotifyService.Options;
using NotifyService.Repositories;
using NotifyService.Services;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(5161, o => o.Protocols = HttpProtocols.Http1);
});

// Dang ky cac dich vu: Controllers, Redis, Postgres repo, SignalR hub, worker doc queue
builder.Services.AddControllers();
builder.Services.AddSignalR();

builder.Services.Configure<RedisOptions>(builder.Configuration.GetSection("Redis"));
builder.Services.Configure<PostgresOptions>(builder.Configuration.GetSection("Postgres"));

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var redisOptions = sp.GetRequiredService<IOptions<RedisOptions>>().Value;
    var configuration = ConfigurationOptions.Parse(redisOptions.ConnectionString);
    configuration.AbortOnConnectFail = false; // Khong kill service neu Redis tam down
    configuration.ConnectRetry = 2;
    return ConnectionMultiplexer.Connect(configuration);
});

builder.Services.AddScoped<INotifyRepository, NotifyRepository>();
builder.Services.AddHostedService<OrderQueueWorker>(); // Worker doc Redis -> luu DB -> realtime

var app = builder.Build();

app.UseHttpsRedirection();

app.MapControllers();
app.MapHub<NotificationHub>("/notifyHub"); // endpoint SignalR cho admin
app.MapGet("/health", () => Results.Ok("ok"));

// Tao bang notifications ngay khi service start
using (var scope = app.Services.CreateScope())
{
    var repo = scope.ServiceProvider.GetRequiredService<INotifyRepository>();
    await repo.EnsureTableAsync();
}

app.Run();
