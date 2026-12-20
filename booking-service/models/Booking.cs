// Booking-entity: én tur med status og optimistic-concurrency-version.
namespace BookingService.Models
{
    public class Booking
    {
        public Guid Id { get; set; }
        public string CarId { get; set; } = string.Empty;
        public string? UserId { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public BookingStatus Status { get; set; }
        public uint Version { get; set; } = 0;

    }

    public enum BookingStatus
    {
        Pending = 0,
        Confirmed = 1,
        Active = 2,
        Completed = 3,
        Cancelled = 4
    }
}