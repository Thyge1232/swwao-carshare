namespace PaymentService.Events;

public class FundsReservedEvent
{
    public Guid BookingId { get; set; }
    public string CarId { get; set; } = string.Empty;
    public string ReservationId { get; set; } = string.Empty;
}
