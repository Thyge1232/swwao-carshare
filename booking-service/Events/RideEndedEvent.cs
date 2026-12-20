namespace BookingService.Events;

public class RideEndedEvent
{
    public Guid BookingId { get; set; }
    public string CarId { get; set; } = string.Empty;
}