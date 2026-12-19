using DiscordGeminiAdmin.Application;
using DiscordGeminiAdmin.Infrastructure;
using DiscordGeminiAdmin.Infrastructure.Persistence;
using DiscordGeminiAdmin.Presentation.Discord;
using Serilog;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSerilog((_, logger) => logger.ReadFrom.Configuration(builder.Configuration));

builder.Services.AddApplication();
// Важно: сначала регистрируем Discord Gateway, чтобы GatewayClient стартовал до фоновых аудио/джоб-сервисов.
builder.Services.AddDiscord();
builder.Services.AddInfrastructure(builder.Configuration);

var host = builder.Build();

await host.Services.ApplyMigrationsAsync();
host.UseDiscord();

await host.RunAsync();
