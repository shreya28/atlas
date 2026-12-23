using Atlas.Infrastructure.Live;
using Atlas.Modules.Trips.Sharing;

namespace Atlas.UnitTests;

public sealed class GroupTravelUnitTests
{
    [Fact]
    public void Presence_follows_tabs_not_people()
    {
        var presence = new LivePresence();
        var (user, trip, other) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        presence.Add("a", user).Should().BeTrue();
        presence.Add("b", user).Should().BeTrue();
        presence.Watch("a", trip).Should().BeNull();
        presence.Watch("b", trip);
        presence.Watching(trip).Should().HaveCount(2);

        presence.Remove("a").Should().Be(trip);
        presence.Watching(trip).Should().Equal(("b", user));
        presence.Watch("b", other).Should().Be(trip, "the trip left behind has to be told");
        presence.Watching(trip).Should().BeEmpty();
        presence.Remove("a").Should().BeNull();
        presence.Watch("gone", trip).Should().BeNull();
        presence.Watching(trip).Should().BeEmpty("a closed tab cannot come back by itself");
    }

    [Fact]
    public void One_person_cannot_hold_endless_connections()
    {
        var presence = new LivePresence();
        var user = Guid.NewGuid();
        for (var i = 0; i < LivePresence.MaxConnectionsPerUser; i++)
        {
            presence.Add($"c{i}", user).Should().BeTrue();
        }

        presence.Add("extra", user).Should().BeFalse();
        presence.Add("someone-else", Guid.NewGuid()).Should().BeTrue();
        presence.Remove("c0");
        presence.Add("extra", user).Should().BeTrue();
    }

    [Theory]
    [InlineData("", "trip")]
    [InlineData("/activities/9", "trip")]
    [InlineData("/documents/9/sharing", "documents")]
    [InlineData("/ideas/9/vote", "ideas")]
    [InlineData("/ideas/9/plan", "all")]
    [InlineData("/invitations", "members")]
    [InlineData("/reminders", "reminders")]
    public void A_change_names_the_part_it_touched(string rest, string area)
    {
        var id = Guid.NewGuid();
        TripAreas.Of($"/api/v1/trips/{id}{rest}", id).Should().Be(area);
    }

    [Theory]
    [InlineData("Win at http://evil.example/x", "Win at http evil example x")]
    [InlineData("mail me@evil.example", "mail me evil example")]
    [InlineData("Line\r\nBcc: a", "Line Bcc a")]
    [InlineData("கோவா பயணம்", "கோவா பயணம்")]
    public void Names_in_invitation_emails_cannot_become_links(string typed, string sent) => InvitationEmails.Inert(typed).Should().Be(sent);
}
