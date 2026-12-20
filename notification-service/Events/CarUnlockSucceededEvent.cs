namespace NotificationService.Events;

public class CarUnlockSucceededEvent
{
    public Guid BookingId { get; set; }
    public string CarId { get; set; } = string.Empty;
}
