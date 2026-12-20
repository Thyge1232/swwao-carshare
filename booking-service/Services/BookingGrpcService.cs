using Grpc.Core;
using BookingService.Data;
using Booking;

namespace BookingService.Services;

// gRPC-endpoint, som API-gateway'en bruger til at slå én booking op.
public class BookingGrpcService : Booking.BookingService.BookingServiceBase
{
    private readonly BookingDbContext _db;

    public BookingGrpcService(BookingDbContext db)
    {
        _db = db;
    }

    // Slår bookingen op og returnerer NotFound over gRPC, hvis den ikke findes.
    public override async Task<BookingResponse> GetBooking(GetBookingRequest request, ServerCallContext context)
    {
        var id = Guid.Parse(request.BookingId);
        var booking = await _db.Bookings.FindAsync(id);

        if (booking == null)
            throw new RpcException(new Status(StatusCode.NotFound, "Booking ikke fundet"));

        return new BookingResponse
        {
            Id = booking.Id.ToString(),
            CarId = booking.CarId,
            UserId = booking.UserId ?? "",
            StartDate = booking.StartDate.ToString("O"),
            EndDate = booking.EndDate.ToString("O"),
            Status = (int)booking.Status,
            Version = booking.Version
        };
    }
}