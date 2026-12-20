// EF Core-kontekst; Version bruger PostgreSQLs xmin som concurrency-token.
using Microsoft.EntityFrameworkCore;

namespace BookingService.Data
{
    public class BookingDbContext : DbContext
    {
        public BookingDbContext(DbContextOptions<BookingDbContext> options) : base(options) { }

        public DbSet<BookingService.Models.Booking> Bookings { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BookingService.Models.Booking>()
                .Property(b => b.Version)
                .IsRowVersion();
        }
    }
}