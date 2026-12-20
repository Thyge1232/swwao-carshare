using System;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Polly;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using BookingService.Data;
using BookingService.Models;
using BookingService.Events;
using BookingService.Services;

// Lytter på saga-events og opdaterer bookingens status (Confirm, Active eller Cancelled).
public class RabbitMqConsumer : BackgroundService
{
    private static readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqProducer _producer;
    private readonly object _channelLock = new();

    public RabbitMqConsumer(IServiceScopeFactory scopeFactory, RabbitMqProducer producer)
    {
        _scopeFactory = scopeFactory;
        _producer = producer;
    }

    // Forbinder med RabbitMQ med Polly-retry og opsætter kø, bindinger og beskedbehandling.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retryPolicy = Policy
            .Handle<Exception>()
            .WaitAndRetryForeverAsync(
                retryAttempt => TimeSpan.FromSeconds(Math.Min(Math.Pow(2, retryAttempt), 30)),
                (exception, timeSpan) =>
                {
                    Console.WriteLine($"[Polly] Forbindelse til RabbitMQ fejlede. Prøver igen om {timeSpan.TotalSeconds}s. Fejl: {exception.Message}");
                });

        IConnection connection = null!;
        IModel channel = null!;

        try
        {
            await retryPolicy.ExecuteAsync(async () =>
            {
                var host = Environment.GetEnvironmentVariable("RABBITMQ__HOST") ?? "localhost";
                var factory = new ConnectionFactory()
                {
                    HostName = host,
                    DispatchConsumersAsync = true
                };
                connection = factory.CreateConnection();
                channel = connection.CreateModel();
                Console.WriteLine("[Polly/RabbitMQ] Forbundet og klar.");
            });
        }
        catch (OperationCanceledException)
        {
            return;
        }

        channel.ExchangeDeclare("car-sharing", "topic", durable: true);
        channel.QueueDeclare("booking-service-queue", durable: true, exclusive: false, autoDelete: false);
        channel.QueueBind("booking-service-queue", "car-sharing", "car.unlock.succeeded");
        channel.QueueBind("booking-service-queue", "car-sharing", "car.unlock.failed");
        channel.QueueBind("booking-service-queue", "car-sharing", "booking.funds.reserved");
        channel.BasicQos(0, 1, false);

        var consumer = new AsyncEventingBasicConsumer(channel);

        consumer.Received += async (model, ea) =>
        {
            var message = Encoding.UTF8.GetString(ea.Body.ToArray());
            var routingKey = ea.RoutingKey;

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();

                try
                {
                    Console.WriteLine($"[RabbitMQ] Modtog besked: {routingKey}");
                    switch (routingKey)
                    {
                        case "booking.funds.reserved":
                            var fundsEvt = JsonSerializer.Deserialize<FundsReservedEvent>(message, _jsonOptions);


                            if (fundsEvt == null)
                            {
                                Console.WriteLine($"[RabbitMQ] FEJL: Kunne ikke deserialisere FundsReservedEvent: {message}");
                                lock (_channelLock)
                                {
                                    channel.BasicNack(ea.DeliveryTag, false, false);
                                }
                                return;
                            }

                            var booking = await db.Bookings.FindAsync(fundsEvt.BookingId);
                            if (booking != null && booking.Status == BookingStatus.Pending)
                            {
                                booking.Status = BookingStatus.Confirmed;
                                try
                                {
                                    await db.SaveChangesAsync();
                                    Console.WriteLine($"[Saga] Booking {fundsEvt.BookingId} bekræftet (Penge reserveret).");
                                }
                                catch (DbUpdateConcurrencyException)
                                {
                                    Console.WriteLine($"[Concurrency] Concurrency konflikt for {fundsEvt.BookingId}. Requeue besked.");
                                    lock (_channelLock)
                                    {
                                        channel.BasicNack(ea.DeliveryTag, false, true);
                                    }
                                    return;
                                }
                            }
                            break;

                        case "car.unlock.succeeded":
                            var successEvt = JsonSerializer.Deserialize<CarUnlockSucceededEvent>(message, _jsonOptions);
                            if (successEvt == null)
                            {
                                lock (_channelLock) { channel.BasicNack(ea.DeliveryTag, false, false); }
                                return;
                            }
                            await HandleCarUnlockSucceeded(db, successEvt);
                            break;

                        case "car.unlock.failed":
                            var failEvt = JsonSerializer.Deserialize<CarUnlockFailedEvent>(message, _jsonOptions);
                            if (failEvt == null)
                            {
                                lock (_channelLock) { channel.BasicNack(ea.DeliveryTag, false, false); }
                                return;
                            }
                            await HandleCarUnlockFailed(db, failEvt);
                            break;
                    }

                    lock (_channelLock)
                    {
                        channel.BasicAck(ea.DeliveryTag, false);
                    }
                }
                catch (JsonException ex)
                {
                    Console.WriteLine($"[RabbitMQ] Ugyldig JSON for {routingKey}: {ex.Message}. Dropper besked.");
                    lock (_channelLock)
                    {
                        channel.BasicNack(ea.DeliveryTag, false, false);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[RabbitMQ] Kritisk uventet fejl ved behandling af {routingKey}: {ex.Message}");
                    lock (_channelLock)
                    {
                        channel.BasicNack(ea.DeliveryTag, false, true);
                    }
                }
            }
        };

        channel.BasicConsume(queue: "booking-service-queue", autoAck: false, consumer: consumer);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }


    // Saga-trin: bilen er låst op, så bookingen bliver Active.
    private async Task HandleCarUnlockSucceeded(BookingDbContext db, CarUnlockSucceededEvent evt)
    {
        var booking = await db.Bookings.FindAsync(evt.BookingId);
        // Accept both Pending and Confirmed to handle the parallel booking.funds.reserved race condition.
        if (booking != null && (booking.Status == BookingStatus.Confirmed || booking.Status == BookingStatus.Pending))
        {
            booking.Status = BookingStatus.Active;
            try
            {
                await db.SaveChangesAsync();
                Console.WriteLine($"[Saga] SUCCESS: Booking {evt.BookingId} er nu Active.");
            }
            catch (DbUpdateConcurrencyException)
            {
                Console.WriteLine($"[Concurrency] Success-update fejlede for {evt.BookingId}. Requeue besked.");
                throw;
            }
        }
    }

    // Kompensation: oplåsningen fejlede; bookingen annulleres og booking.cancelled udgives.
    private async Task HandleCarUnlockFailed(BookingDbContext db, CarUnlockFailedEvent evt)
    {
        var booking = await db.Bookings.FindAsync(evt.BookingId);
        if (booking != null && (booking.Status == BookingStatus.Confirmed || booking.Status == BookingStatus.Pending))
        {
            booking.Status = BookingStatus.Cancelled;
            try
            {
                await db.SaveChangesAsync();
                Console.WriteLine($"[Saga] COMPENSATION: Booking {evt.BookingId} annulleret i DB.");

                _producer.PublishBookingCancelled(new BookingCancelledEvent
                {
                    BookingId = evt.BookingId,
                    Reason = evt.Reason
                });
            }
            catch (DbUpdateConcurrencyException)
            {
                Console.WriteLine($"[Concurrency] Fejl under annullering af {evt.BookingId} (Concurrency konflikt).");
                throw;
            }
        }
    }
}