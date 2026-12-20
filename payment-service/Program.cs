// Payment-service: simulerer betalinger og refunderer dem som led i sagaens kompensation.
using Microsoft.EntityFrameworkCore;
using PaymentService.Data;
using PaymentService.Services;
using Polly;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;


var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<PaymentDbContext>(options =>
    options.UseNpgsql(connectionString)
);

builder.Services.AddSingleton<RabbitMqProducer>();
builder.Services.AddHostedService<RabbitMqConsumer>();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<PaymentDbContext>("database_check");

var app = builder.Build();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Name == "database_check"
});

// Kører EF Core-migrationer med Polly-retry, indtil databasen er klar.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();

    var dbRetryPolicy = Policy
        .Handle<Exception>()
        .WaitAndRetry(5, _ => TimeSpan.FromSeconds(5), (exception, timeSpan, retryCount, context) =>
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"[Polly] Database ikke klar for Payment (forsøg {retryCount}/5). Venter {timeSpan.TotalSeconds}s... Fejl: {exception.Message}");
            Console.ResetColor();
        });

    dbRetryPolicy.Execute(() =>
    {
        Console.WriteLine("[Polly] Forsøger at køre database migration for Payment Service...");
        db.Database.Migrate();
        Console.WriteLine("[Polly] Database migration gennemført for Payment Service!");
    });
}


app.MapGet("/", () => "Payment Service kører!");

app.Run();