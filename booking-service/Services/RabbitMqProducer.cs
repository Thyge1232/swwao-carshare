using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using BookingService.Events;
using BookingService.Services;


// Udgiver booking-events til exchange "car-sharing" med persistent levering.
namespace BookingService.Services;

public class RabbitMqProducer
{
    private readonly string _host;
    private readonly object _channelLock = new();
    private IConnection? _connection;
    private IModel? _channel;

    private static readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };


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

    // Serialiserer og udgiver en besked synkront under lock (delt kanal er ikke trådsikker).
    private void Publish(string routingKey, object payload)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, _jsonOptions));
        lock (_channelLock)
        {
            EnsureConnected();
            var props = _channel!.CreateBasicProperties();
            props.Persistent = true;
            props.ContentType = "application/json";
            _channel.BasicPublish("car-sharing", routingKey, props, body);
        }
    }

    public void PublishBookingCancelled(BookingCancelledEvent evt)
    {
        Publish("booking.cancelled", evt);
        Console.WriteLine($"[Saga] BookingCancelled publiceret for {evt.BookingId}");
    }

    public void PublishRideEnded(RideEndedEvent evt)
    {
        Publish("ride.ended", evt);
        Console.WriteLine($"[Saga] RideEnded publiceret for {evt.BookingId}");
    }

    public void PublishRideRequested(RideRequestedEvent rideEvent)
    {
        Publish("booking.ride.requested", rideEvent);
    }
}