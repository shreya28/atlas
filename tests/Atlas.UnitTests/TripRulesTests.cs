using System.Text;
using Atlas.Modules.Trips.Documents;
using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Features;

namespace Atlas.UnitTests;

public sealed class TripRulesTests
{
    [Theory]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, "application/pdf", ".pdf")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 }, "image/jpeg", ".jpg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }, "image/png", ".png")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0x10, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 }, "image/webp", ".webp")]
    public void Allowed_files_are_recognised_by_their_first_bytes(byte[] head, string type, string extension) =>
        FileSignatures.Detect(head).Should().Be((type, extension));

    [Theory]
    [InlineData("<html><script>")]
    [InlineData("PK\u0003\u0004 zip or docx")]
    [InlineData("RIFF....WAVE")]
    [InlineData("%PD")]
    [InlineData("")]
    public void Anything_else_is_not_recognised(string start) =>
        FileSignatures.Detect(Encoding.Latin1.GetBytes(start)).Should().BeNull();

    [Theory]
    [InlineData("ticket.pdf", ".pdf", "ticket.pdf")]
    [InlineData("C:\\Users\\asha\\Desktop\\visa.PDF", ".pdf", "visa.pdf")]
    [InlineData("../../etc/passwd", ".pdf", "passwd.pdf")]
    [InlineData("boarding<pass>.html", ".pdf", "boardingpass.pdf")]
    [InlineData("photo.png.exe", ".png", "photo.png.png")]
    [InlineData("   ", ".jpg", "document.jpg")]
    [InlineData(null, ".webp", "document.webp")]
    [InlineData("...", ".pdf", "document.pdf")]
    [InlineData("tab\there.pdf", ".pdf", "tabhere.pdf")]
    public void File_names_lose_folders_and_unsafe_characters_and_keep_the_real_extension(string? name, string extension, string expected) =>
        FileSignatures.SafeFileName(name, extension).Should().Be(expected);

    [Fact]
    public void Long_file_names_are_shortened() =>
        FileSignatures.SafeFileName(new string('a', 500) + ".pdf", ".pdf").Should().HaveLength(124);

    [Fact]
    public void A_new_order_applies_only_to_exactly_the_current_items()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var items = new[] { new Item(a), new Item(b), new Item(c) };

        Reordering.TryApply(items, i => i.Id, [c, a, b], (i, p) => i.Position = p).Should().BeTrue();
        items.OrderBy(i => i.Position).Select(i => i.Id).Should().Equal(c, a, b);

        Reordering.TryApply(items, i => i.Id, [a, b], (i, p) => i.Position = -1).Should().BeFalse();
        Reordering.TryApply(items, i => i.Id, [a, a, b], (i, p) => i.Position = -1).Should().BeFalse();
        Reordering.TryApply(items, i => i.Id, [a, b, Guid.NewGuid()], (i, p) => i.Position = -1).Should().BeFalse();
        Reordering.TryApply(items, i => i.Id, null, (i, p) => i.Position = -1).Should().BeFalse();
        items.Should().OnlyContain(i => i.Position >= 0, "a refused order changes nothing");
    }

    [Theory]
    [InlineData("2027-01-09", "Upcoming")]
    [InlineData("2027-01-10", "Ongoing")]
    [InlineData("2027-01-12", "Ongoing")]
    [InlineData("2027-01-13", "Past")]
    public void A_trip_is_upcoming_ongoing_or_past_by_its_dates(string today, string phase)
    {
        var trip = new Trip(Guid.NewGuid()) { Title = "t", TimeZone = "UTC", Currency = "INR", StartDate = new DateOnly(2027, 1, 10), EndDate = new DateOnly(2027, 1, 12) };
        trip.PhaseOn(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture)).ToString().Should().Be(phase);
        trip.DayCount.Should().Be(3);
    }

    [Fact]
    public void Today_is_read_in_the_trip_s_own_time_zone()
    {
        // 20:00 UTC on 9 January is already 10 January in Tokyo, still 9 January in Los Angeles.
        var instant = new DateTimeOffset(2027, 1, 9, 20, 0, 0, TimeSpan.Zero);
        TripRules.TodayIn("Asia/Tokyo", instant).Should().Be(new DateOnly(2027, 1, 10));
        TripRules.TodayIn("America/Los_Angeles", instant).Should().Be(new DateOnly(2027, 1, 9));
        TripRules.TodayIn("UTC", instant).Should().Be(new DateOnly(2027, 1, 9));
    }

    [Theory]
    [InlineData("Asia/Kolkata", true)]
    [InlineData("Europe/Lisbon", true)]
    [InlineData("UTC", true)]
    [InlineData("India Standard Time", false)] // Windows ids are not accepted: clients and servers must agree.
    [InlineData("Mars/Olympus", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_IANA_time_zones_are_accepted(string? id, bool known) =>
        TripRules.IsKnownTimeZone(id).Should().Be(known);

    private sealed class Item(Guid id)
    {
        public Guid Id { get; } = id;

        public int Position { get; set; }
    }
}
