using Atlas.Modules.Trips.Domain;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Persistence;

/// <summary>Owns the <c>trips</c> schema: trips and everything planned for them. Deleting a trip deletes every row below it.</summary>
public sealed class TripsDbContext(DbContextOptions<TripsDbContext> options) : DbContext(options)
{
    public const string Schema = "trips";

    public DbSet<Trip> Trips => Set<Trip>();

    public DbSet<TripMember> Members => Set<TripMember>();

    public DbSet<TripStop> Stops => Set<TripStop>();

    public DbSet<ItineraryDay> Days => Set<ItineraryDay>();

    public DbSet<Activity> Activities => Set<Activity>();

    public DbSet<Stay> Stays => Set<Stay>();

    public DbSet<TransportLeg> Transport => Set<TransportLeg>();

    public DbSet<TripDocument> Documents => Set<TripDocument>();

    public DbSet<PackingItem> Packing => Set<PackingItem>();

    public DbSet<Reminder> Reminders => Set<Reminder>();

    public DbSet<TripInvitation> Invitations => Set<TripInvitation>();

    public DbSet<TripIdea> Ideas => Set<TripIdea>();

    public DbSet<IdeaVote> Votes => Set<IdeaVote>();

    public DbSet<TripMessage> Messages => Set<TripMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Trip>(e =>
        {
            e.ToTable("trips", t =>
            {
                t.HasCheckConstraint("ck_trips_dates", $"end_date >= start_date AND end_date - start_date < {Trip.MaxDays}");
                t.HasCheckConstraint("ck_trips_currency", "currency ~ '^[A-Z]{3}$'");
                t.HasCheckConstraint("ck_trips_status", "status IN ('Planning','Booked','Cancelled')");
            });
            e.HasKey(t => t.Id);
            e.Property(t => t.Title).HasMaxLength(Trip.MaxTitle);
            e.Property(t => t.TimeZone).HasMaxLength(64);
            e.Property(t => t.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.Notes).HasMaxLength(Trip.MaxNotes);
            e.Property(t => t.Version).IsRowVersion();
            e.HasIndex(t => new { t.OwnerId, t.StartDate });
            e.HasMany(t => t.Members).WithOne().HasForeignKey(m => m.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(t => t.Stops).WithOne().HasForeignKey(s => s.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(t => t.Days).WithOne().HasForeignKey(d => d.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(t => t.Stays).WithOne().HasForeignKey(s => s.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(t => t.Transport).WithOne().HasForeignKey(l => l.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(t => t.Documents).WithOne().HasForeignKey(d => d.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(t => t.Packing).WithOne().HasForeignKey(p => p.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(t => t.Reminders).WithOne().HasForeignKey(r => r.TripId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TripMember>(e =>
        {
            e.ToTable("trip_members", t => t.HasCheckConstraint("ck_trip_members_role", "role IN ('Owner','Editor','Viewer')"));
            e.HasKey(m => new { m.TripId, m.UserId });
            e.Property(m => m.Role).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(m => m.UserId);

            // Exactly one owner per trip.
            e.HasIndex(m => m.TripId).IsUnique().HasFilter("role = 'Owner'").HasDatabaseName("ux_trip_members_one_owner");
        });

        modelBuilder.Entity<TripStop>(e =>
        {
            e.ToTable("trip_stops", t =>
            {
                t.HasCheckConstraint("ck_trip_stops_dates", "depart_on IS NULL OR arrive_on IS NULL OR depart_on >= arrive_on");
                t.HasCheckConstraint("ck_trip_stops_coordinates", "(latitude IS NULL) = (longitude IS NULL)");
            });
            e.HasKey(s => s.Id);
            e.Property(s => s.DestinationSlug).HasMaxLength(80);
            e.Property(s => s.Name).HasMaxLength(100);
            e.Property(s => s.Country).HasMaxLength(100);
            e.HasIndex(s => new { s.TripId, s.Position });
        });

        modelBuilder.Entity<ItineraryDay>(e =>
        {
            e.ToTable("itinerary_days");
            e.HasKey(d => d.Id);
            e.Property(d => d.Title).HasMaxLength(ItineraryDay.MaxTitle);
            e.Property(d => d.Notes).HasMaxLength(2000);
            e.Property(d => d.Version).IsRowVersion();

            // One row per date. The unique constraint itself is added in the migration as DEFERRABLE, because moving a
            // trip by a few days rewrites dates that collide part-way through; Postgres would reject that row by row.
            e.HasMany(d => d.Activities).WithOne(a => a.Day).HasForeignKey(a => a.DayId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Activity>(e =>
        {
            e.ToTable("activities", t =>
            {
                t.HasCheckConstraint("ck_activities_kind", $"kind IN ({string.Join(',', ActivityKinds.All.Select(k => $"'{k}'"))})");
                t.HasCheckConstraint("ck_activities_cost", "estimated_cost IS NULL OR estimated_cost >= 0");
            });
            e.HasKey(a => a.Id);
            e.Property(a => a.Title).HasMaxLength(Activity.MaxTitle);
            e.Property(a => a.Kind).HasMaxLength(20);
            e.Property(a => a.Place).HasMaxLength(200);
            e.Property(a => a.EstimatedCost).HasPrecision(12, 2);
            e.Property(a => a.BookingReference).HasMaxLength(100);
            e.Property(a => a.Notes).HasMaxLength(2000);
            e.Property(a => a.Version).IsRowVersion();
            e.HasIndex(a => new { a.DayId, a.Position });
            e.HasIndex(a => a.TripId);

            // The trip is reached through the day; this extra key keeps an activity from pointing at another trip's day.
            e.HasOne<Trip>().WithMany().HasForeignKey(a => a.TripId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Stay>(e =>
        {
            e.ToTable("stays", t => t.HasCheckConstraint("ck_stays_dates", "check_out > check_in"));
            e.HasKey(s => s.Id);
            e.Property(s => s.Name).HasMaxLength(120);
            e.Property(s => s.Address).HasMaxLength(300);
            e.Property(s => s.BookingReference).HasMaxLength(100);
            e.Property(s => s.Notes).HasMaxLength(2000);
            e.Property(s => s.Version).IsRowVersion();
            e.HasIndex(s => new { s.TripId, s.CheckIn });
        });

        modelBuilder.Entity<TransportLeg>(e =>
        {
            e.ToTable("transport_legs", t => t.HasCheckConstraint("ck_transport_legs_mode", $"mode IN ({string.Join(',', TransportModes.All.Select(m => $"'{m}'"))})"));
            e.HasKey(l => l.Id);
            e.Property(l => l.Mode).HasMaxLength(10);
            e.Property(l => l.FromPlace).HasMaxLength(120);
            e.Property(l => l.ToPlace).HasMaxLength(120);
            e.Property(l => l.DepartLocal).HasColumnType("timestamp without time zone");
            e.Property(l => l.ArriveLocal).HasColumnType("timestamp without time zone");
            e.Property(l => l.Carrier).HasMaxLength(100);
            e.Property(l => l.BookingReference).HasMaxLength(100);
            e.Property(l => l.Notes).HasMaxLength(2000);
            e.Property(l => l.Version).IsRowVersion();
            e.HasIndex(l => new { l.TripId, l.DepartLocal });
        });

        modelBuilder.Entity<TripDocument>(e =>
        {
            e.ToTable("trip_documents", t =>
            {
                t.HasCheckConstraint("ck_trip_documents_kind", $"kind IN ({string.Join(',', DocumentKinds.All.Select(k => $"'{k}'"))})");
                t.HasCheckConstraint("ck_trip_documents_size", $"size_bytes > 0 AND size_bytes <= {TripDocument.MaxBytes}");
            });
            e.HasKey(d => d.Id);
            e.Property(d => d.BlobName).HasMaxLength(200);
            e.HasIndex(d => d.BlobName).IsUnique();
            e.Property(d => d.FileName).HasMaxLength(200);
            e.Property(d => d.ContentType).HasMaxLength(50);
            e.Property(d => d.Kind).HasMaxLength(20);
            e.HasIndex(d => new { d.TripId, d.CreatedAt });
            e.HasIndex(d => d.UploadedBy);
        });

        modelBuilder.Entity<PackingItem>(e =>
        {
            e.ToTable("packing_items");
            e.HasKey(p => p.Id);
            e.Property(p => p.Text).HasMaxLength(120);
            e.Property(p => p.Category).HasMaxLength(40);
            e.HasIndex(p => new { p.TripId, p.Position });
        });

        modelBuilder.Entity<Reminder>(e =>
        {
            e.ToTable("reminders");
            e.HasKey(r => r.Id);
            e.Property(r => r.Text).HasMaxLength(300);
            e.HasIndex(r => new { r.TripId, r.RemindAt });
            e.HasIndex(r => r.UserId);

            // The sender only ever looks for reminders that are due and not yet sent.
            e.HasIndex(r => r.RemindAt).HasFilter("sent_at IS NULL").HasDatabaseName("ix_reminders_due");
        });

        modelBuilder.Entity<TripInvitation>(e =>
        {
            e.ToTable("trip_invitations", t =>
            {
                t.HasCheckConstraint("ck_trip_invitations_role", "role IN ('Editor','Viewer')");
                t.HasCheckConstraint("ck_trip_invitations_status", "status IN ('Pending','Accepted','Declined','Revoked')");
            });
            e.HasKey(i => i.Id);
            e.Property(i => i.Email).HasMaxLength(254);
            e.Property(i => i.Role).HasConversion<string>().HasMaxLength(10);
            e.Property(i => i.Status).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(i => new { i.TripId, i.Email }).IsUnique().HasFilter("status = 'Pending'").HasDatabaseName("ux_trip_invitations_open");
            e.HasIndex(i => i.Email);
            e.HasIndex(i => new { i.InvitedBy, i.CreatedAt });
            e.HasIndex(i => i.CreatedAt);
            e.HasOne<Trip>().WithMany().HasForeignKey(i => i.TripId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TripIdea>(e =>
        {
            e.ToTable("trip_ideas", t => t.HasCheckConstraint("ck_trip_ideas_kind", $"kind IN ({string.Join(',', ActivityKinds.All.Select(k => $"'{k}'"))})"));
            e.HasKey(i => i.Id);
            e.Property(i => i.Title).HasMaxLength(Activity.MaxTitle);
            e.Property(i => i.Kind).HasMaxLength(20);
            e.Property(i => i.Place).HasMaxLength(200);
            e.Property(i => i.Notes).HasMaxLength(1000);
            e.Property(i => i.Version).IsRowVersion();
            e.HasIndex(i => i.TripId);
            e.HasIndex(i => i.SuggestedBy);
            e.HasOne<Trip>().WithMany().HasForeignKey(i => i.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(i => i.Votes).WithOne().HasForeignKey(v => v.IdeaId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IdeaVote>(e =>
        {
            e.ToTable("idea_votes", t => t.HasCheckConstraint("ck_idea_votes_value", "value IN (-1, 1)"));
            e.HasKey(v => new { v.IdeaId, v.UserId });
            e.HasIndex(v => v.UserId);
        });

        modelBuilder.Entity<TripMessage>(e =>
        {
            e.ToTable("trip_messages");
            e.HasKey(m => m.Id);
            e.Property(m => m.Text).HasMaxLength(TripMessage.MaxLength);
            e.HasIndex(m => new { m.TripId, m.CreatedAt });
            e.HasIndex(m => m.AuthorId);
            e.HasOne<Trip>().WithMany().HasForeignKey(m => m.TripId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
