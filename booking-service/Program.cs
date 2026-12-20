// Booking-service: ejer bookinger i PostgreSQL og styrer deres livscyklus via REST, gRPC og saga-events.
using BookingService.Data;
using BookingService.Events;
using BookingService.Models;
using BookingService.Services;
using Microsoft.EntityFrameworkCore;
using Polly;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<BookingDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddGrpc();
builder.Services.AddSingleton<RabbitMqProducer>();
builder.Services.AddHostedService<RabbitMqConsumer>();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<BookingDbContext>("database_check");


var app = builder.Build();

app.MapGrpcService<BookingGrpcService>();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = (check) => check.Name == "database_check"
});

// Starter en booking som Pending og udgiver booking.ride.requested til resten af sagaen.
app.MapPost("/api/bookings", async (BookingService.Models.Booking newBooking, BookingDbContext db, RabbitMqProducer producer) =>
{
    newBooking.Id = Guid.NewGuid();
    newBooking.Status = BookingStatus.Pending;
    db.Bookings.Add(newBooking);
    await db.SaveChangesAsync();
    var rideEvent = new RideRequestedEvent
    {
        BookingId = newBooking.Id,
        CarId = newBooking.CarId,
        UserId = newBooking.UserId ?? string.Empty,
        StartDate = newBooking.StartDate,
        EndDate = newBooking.EndDate
    };
    producer.PublishRideRequested(rideEvent);
    return Results.Created($"/api/bookings/{newBooking.Id}", newBooking);
});

// Henter én booking (bruges af API-gateway'ens REST-kald).
app.MapGet("/api/bookings/{id}", async (Guid id, BookingDbContext db) =>
{
    var booking = await db.Bookings.FindAsync(id);
    return booking != null ? Results.Ok(booking) : Results.NotFound();
});


// Afslutter en aktiv tur, markerer den Completed og udgiver ride.ended.
app.MapPost("/api/bookings/{id}/end", async (Guid id, BookingDbContext db, RabbitMqProducer producer) =>
{
    var booking = await db.Bookings.FindAsync(id);
    if (booking == null) return Results.NotFound();


    if (booking.Status != BookingStatus.Active)
        return Results.BadRequest($"Booking kan ikke afsluttes, da den ikke er aktiv (status er: {booking.Status})");

    booking.Status = BookingStatus.Completed; 
    try
    {
        await db.SaveChangesAsync();
        producer.PublishRideEnded(new RideEndedEvent
        {
            BookingId = booking.Id,
            CarId = booking.CarId
        });
        return Results.Ok(booking);
    }
    catch (DbUpdateConcurrencyException)
    {
        return Results.Conflict("Booking er ændret af en anden proces. Prøv igen.");
    }
});


// Kører EF Core-migrationer med Polly-retry, indtil databasen er klar.
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<BookingDbContext>();

    var dbRetryPolicy = Policy
        .Handle<Exception>()
        .WaitAndRetry(5, _ => TimeSpan.FromSeconds(5), (exception, timeSpan, retryCount, context) =>
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"[Polly] Database ikke klar (forsøg {retryCount}/5). Venter {timeSpan.TotalSeconds}s... Fejl: {exception.Message}");
            Console.ResetColor();
        });

    dbRetryPolicy.Execute(() =>
    {
        Console.WriteLine("[Polly] Forsøger at køre database migration...");
        dbContext.Database.Migrate();
        Console.WriteLine("[Polly] Database migration gennemført!");
    });
}

app.Run();