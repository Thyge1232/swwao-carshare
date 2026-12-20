namespace NotificationService.Events;

public class CarUnlockFailedEvent
{
    public Guid BookingId { get; set; }
    public string Reason { get; set; } = string.Empty;
}
