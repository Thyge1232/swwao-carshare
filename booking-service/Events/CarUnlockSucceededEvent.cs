namespace BookingService.Events;

public class CarUnlockSucceededEvent
{
    public Guid BookingId { get; set; }
    public string? CarId { get; set; }
    public DateTime Timestamp { get; set; }
}