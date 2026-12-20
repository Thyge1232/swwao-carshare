namespace PaymentService.Events;

public class RideRequestedEvent
{
    public Guid BookingId { get; set; }
    public string CarId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
}