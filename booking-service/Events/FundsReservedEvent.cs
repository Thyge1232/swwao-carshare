namespace BookingService.Events;

public class FundsReservedEvent
{
    public Guid BookingId { get; set; }
    public string? CarId { get; set; }
    public string ReservationId { get; set; } = string.Empty;
}