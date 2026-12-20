using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using PaymentService.Events;

namespace PaymentService.Services;

// Udgiver booking.funds.reserved, når pengene er reserveret.
public class RabbitMqProducer
{
    private readonly string _host;
    private readonly object _channelLock = new();
    private IConnection? _connection;
    private IModel? _channel;
    private readonly JsonSerializerOptions _options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public RabbitMqProducer()
    {
        _host = Environment.GetEnvironmentVariable("RABBITMQ__HOST") ?? "localhost";
    }

    // Åbner forbindelse og kanal igen, hvis RabbitMQ-forbindelsen er faldet.
    private void EnsureConnected()
    {
        if (_connection?.IsOpen == true) return;
        var factory = new ConnectionFactory() { HostName = _host };
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        _channel.ExchangeDeclare("car-sharing", "topic", durable: true);
    }

    public void PublishFundsReserved(FundsReservedEvent evt)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(evt, _options));
        lock (_channelLock)
        {
            EnsureConnected();
            var props = _channel!.CreateBasicProperties();
            props.Persistent = true;
            props.ContentType = "application/json";
            _channel.BasicPublish("car-sharing", "booking.funds.reserved", props, body);
        }

        Console.WriteLine($"[Payment] Udgivet: booking.funds.reserved for {evt.BookingId}");
    }
}