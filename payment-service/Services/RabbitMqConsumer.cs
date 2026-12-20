using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Polly;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using PaymentService.Data;
using PaymentService.Events;
using PaymentService.Models;

namespace PaymentService.Services;

// Lytter på ride- og annullerings-events: opretter betaling eller refunderer den.
public class RabbitMqConsumer : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqProducer _producer;
    private readonly object _channelLock = new();
    private static readonly JsonSerializerOptions _options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public RabbitMqConsumer(IServiceScopeFactory scopeFactory, RabbitMqProducer producer)
    {
        _scopeFactory = scopeFactory;
        _producer = producer;
    }

    // Forbinder med Polly-retry og opsætter kø, bindinger og beskedbehandling.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = Environment.GetEnvironmentVariable("RABBITMQ__HOST") ?? "localhost",
            DispatchConsumersAsync = true
        };

        var connection = await Policy.Handle<Exception>()
            .WaitAndRetryForeverAsync(_ => TimeSpan.FromSeconds(5))
            .ExecuteAsync(() => Task.FromResult(factory.CreateConnection()));

        using var channel = connection.CreateModel();
        channel.ExchangeDeclare("car-sharing", "topic", durable: true);
        channel.QueueDeclare("payment-service-queue", durable: true, false, false);
        channel.QueueBind("payment-service-queue", "car-sharing", "booking.ride.requested");
        channel.QueueBind("payment-service-queue", "car-sharing", "booking.cancelled");
        channel.BasicQos(0, 1, false);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.Received += async (model, ea) =>
        {
            var message = Encoding.UTF8.GetString(ea.Body.ToArray());
            var routingKey = ea.RoutingKey;

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();

            try
            {
                switch (routingKey)
                {
                    case "booking.ride.requested":
                        var rideEvt = JsonSerializer.Deserialize<RideRequestedEvent>(message, _options);
                        if (rideEvt == null)
                        {
                            lock (_channelLock) { channel.BasicNack(ea.DeliveryTag, false, false); }
                            return;
                        }

                        // Simulerer en betaling én gang pr. booking (idempotent) og udgiver booking.funds.reserved.
                        Console.WriteLine($"[Payment] Behandler betaling for booking: {rideEvt.BookingId}");
                        var existing = await db.Payments.FirstOrDefaultAsync(p => p.BookingId == rideEvt.BookingId, stoppingToken);
                        if (existing == null)
                        {
                            var reservationId = Guid.NewGuid().ToString();
                            var payment = new Payment
                            {
                                BookingId = rideEvt.BookingId,
                                UserId = rideEvt.UserId,
                                Amount = 0m,
                                Status = PaymentStatus.Succeeded,
                                PaymentMethod = "Simulated",
                                TransactionId = reservationId,
                                CreatedAt = DateTime.UtcNow
                            };
                            db.Payments.Add(payment);
                            await db.SaveChangesAsync(stoppingToken);

                            _producer.PublishFundsReserved(new FundsReservedEvent
                            {
                                BookingId = rideEvt.BookingId,
                                CarId = rideEvt.CarId,
                                ReservationId = reservationId
                            });
                        }
                        break;

                    case "booking.cancelled":
                        var cancelEvt = JsonSerializer.Deserialize<BookingCancelledEvent>(message, _options);
                        if (cancelEvt == null)
                        {
                            lock (_channelLock) { channel.BasicNack(ea.DeliveryTag, false, false); }
                            return;
                        }

                        // Kompenserende handling: bookingen blev annulleret, så betalingen markeres Refunded.
                        Console.WriteLine($"[Saga/Payment] COMPENSATING: Annullerer og refunderer betaling for booking {cancelEvt.BookingId}. Årsag: {cancelEvt.Reason}");
                        var paymentToRefund = await db.Payments.FirstOrDefaultAsync(p => p.BookingId == cancelEvt.BookingId, stoppingToken);
                        if (paymentToRefund != null && paymentToRefund.Status != PaymentStatus.Refunded)
                        {
                            paymentToRefund.Status = PaymentStatus.Refunded;
                            paymentToRefund.FailureReason = cancelEvt.Reason;
                            paymentToRefund.UpdatedAt = DateTime.UtcNow;
                            paymentToRefund.Version++;
                            await db.SaveChangesAsync(stoppingToken);
                        }
                        Console.WriteLine($"[Saga/Payment] SUCCESS: Penge er frigivet for {cancelEvt.BookingId}");
                        break;
                }

                lock (_channelLock) { channel.BasicAck(ea.DeliveryTag, false); }
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"[Payment Error] Ugyldig JSON ({routingKey}): {ex.Message}. Dropper besked.");
                lock (_channelLock) { channel.BasicNack(ea.DeliveryTag, false, false); }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Payment Error] Kunne ikke behandle besked ({routingKey}): {ex.Message}");
                lock (_channelLock) { channel.BasicNack(ea.DeliveryTag, false, true); }
            }
        };

        channel.BasicConsume("payment-service-queue", false, consumer);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}
