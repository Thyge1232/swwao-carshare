namespace BookingService.Events;

public class RideRequestedEvent
{
    public Guid BookingId { get; set; }
    public string? CarId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}