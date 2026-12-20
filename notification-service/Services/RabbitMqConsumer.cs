using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using NotificationService.Events;
using Polly;

namespace NotificationService.Services;

// Lytter på car.unlock.succeeded/failed og udskriver en simuleret SMS til brugeren.
public class RabbitMqConsumer : BackgroundService
{
    private readonly JsonSerializerOptions _options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // Forbinder med Polly-retry og opsætter kø og bindinger for notifikationer.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory() { HostName = Environment.GetEnvironmentVariable("RABBITMQ__HOST") ?? "localhost" };

        var connection = await Policy.Handle<Exception>()
            .WaitAndRetryForeverAsync(_ => TimeSpan.FromSeconds(5))
            .ExecuteAsync(async () => factory.CreateConnection());

        using var channel = connection.CreateModel();
        channel.ExchangeDeclare("car-sharing", "topic", durable: true);
        channel.QueueDeclare("notification-queue", durable: true, false, false);

        channel.QueueBind("notification-queue", "car-sharing", "car.unlock.succeeded");
        channel.QueueBind("notification-queue", "car-sharing", "car.unlock.failed");

        var consumer = new EventingBasicConsumer(channel);
        consumer.Received += (model, ea) =>
        {
            var message = Encoding.UTF8.GetString(ea.Body.ToArray());

            try
            {
                if (ea.RoutingKey == "car.unlock.succeeded")
                {
                    var evt = JsonSerializer.Deserialize<CarUnlockSucceededEvent>(message, _options);
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine($"[NOTIFIKATION] SMS til bruger: Din bil {evt?.CarId} er låst op!");
                    Console.ResetColor();
                }
                else if (ea.RoutingKey == "car.unlock.failed")
                {
                    var evt = JsonSerializer.Deserialize<CarUnlockFailedEvent>(message, _options);
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[NOTIFIKATION] SMS til bruger: Fejl! Bilen kunne ikke låses op: {evt?.Reason}");
                    Console.ResetColor();
                }

                channel.BasicAck(ea.DeliveryTag, false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NOTIFIKATION ERROR] Fejl under behandling af besked: {ex.Message}");

                channel.BasicNack(ea.DeliveryTag, false, false);
            }
        };

        channel.BasicConsume("notification-queue", false, consumer);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}