using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.Modules.Trips.Sharing;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

/// <summary>Group travel (M7): who gets in, what each role may do, what stays private, and what others hear live.</summary>
public sealed class GroupTravelTests(AtlasApiFactory factory)
{
    private static readonly DateOnly Start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Person(ApiClient Client, string Email, Guid Id);

    private async Task<Person> PersonAsync(string name)
    {
        var (client, email, id) = await TestUsers.SignedInAsync(factory, name);
        return new(client, email, id);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<Guid> TripAsync(Person owner, string title = "Goa together") =>
        (await JsonAsync(await owner.Client.PostAsync("/api/v1/trips", new { title, startDate = D(Start), endDate = D(Start.AddDays(2)) }), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static Task<HttpResponseMessage> InviteAsync(Person owner, Guid trip, string email, string role = "Editor") =>
        owner.Client.PostAsync($"/api/v1/trips/{trip}/invitations", new { email, role });

    private static async Task JoinAsync(Person owner, Guid trip, Person guest, string role)
    {
        var id = (await JsonAsync(await InviteAsync(owner, trip, guest.Email, role), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        (await guest.Client.PostAsync($"/api/v1/trips/invitations/{id}/accept")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<Guid> UploadAsync(Person person, Guid trip, bool share)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", share ? "hotel.pdf" : "passport.pdf");
        form.Add(new StringContent("booking"), "kind");
        form.Add(new StringContent(share ? "true" : "false"), "share");
        return (await JsonAsync(await person.Client.Http.PostAsync($"/api/v1/trips/{trip}/documents", form, Ct), HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private static List<string?> Texts(JsonElement notifications) => [.. notifications.GetProperty("items").EnumerateArray().Select(n => n.GetProperty("text").GetString())];

    // ---------- Invitations ----------

    [Fact]
    public async Task An_invitation_opens_only_for_the_address_it_was_sent_to()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var stranger = await PersonAsync("Stranger");
        var trip = await TripAsync(asha);

        var invitation = await JsonAsync(await InviteAsync(asha, trip, "  " + ravi.Email.ToUpperInvariant()), HttpStatusCode.Created);
        var id = invitation.GetProperty("id").GetGuid();
        var mail = await factory.Mail.WaitForAsync(ravi.Email, "invited you to a trip");
        mail.Text.Should().Contain($"/invitations/{id}").And.Contain("Goa together").And.NotContain(asha.Email);

        // Holding the link is not enough.
        (await stranger.Client.GetJsonAsync("/api/v1/trips/invitations")).GetArrayLength().Should().Be(0);
        var refused = await stranger.Client.PostAsync($"/api/v1/trips/invitations/{id}/accept");
        refused.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await refused.ErrorCodeAsync()).Should().Be("trips.invitation_not_found");
        (await ravi.Client.GetAsync($"/api/v1/trips/{trip}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "an open invitation is not access");

        var seen = (await ravi.Client.GetJsonAsync("/api/v1/trips/invitations"))[0];
        (seen.GetProperty("tripTitle").GetString(), seen.GetProperty("invitedBy").GetString(), seen.GetProperty("role").GetString()).Should().Be(("Goa together", "Asha Rao", "Editor"));
        (await JsonAsync(await ravi.Client.PostAsync($"/api/v1/trips/invitations/{id}/accept"), HttpStatusCode.OK)).GetProperty("id").GetGuid().Should().Be(trip);
        (await ravi.Client.PostAsync($"/api/v1/trips/invitations/{id}/accept")).StatusCode.Should().Be(HttpStatusCode.NotFound, "it works once");

        var detail = await ravi.Client.GetJsonAsync($"/api/v1/trips/{trip}");
        (detail.GetProperty("role").GetString(), detail.GetProperty("people").GetInt32()).Should().Be(("Editor", 2));
        Texts(await asha.Client.GetJsonAsync("/api/v1/notifications")).Should().Contain("Ravi Menon joined “Goa together”.");

        // Emails are the owner's to see, not the group's.
        (await ravi.Client.GetJsonAsync($"/api/v1/trips/{trip}/members")).ToString().Should().Contain("Asha Rao").And.NotContain("@");
    }

    [Fact]
    public async Task Declined_withdrawn_and_expired_invitations_let_nobody_in()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);

        var first = (await JsonAsync(await InviteAsync(asha, trip, ravi.Email), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        (await (await InviteAsync(asha, trip, ravi.Email)).ErrorCodeAsync()).Should().Be("trips.already_invited");
        (await asha.Client.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/invitations/{first}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ravi.Client.PostAsync($"/api/v1/trips/invitations/{first}/accept")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var second = (await JsonAsync(await InviteAsync(asha, trip, ravi.Email), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Invitations.Where(i => i.Id == second)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
        }

        (await ravi.Client.PostAsync($"/api/v1/trips/invitations/{second}/accept")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await asha.Client.GetJsonAsync($"/api/v1/trips/{trip}/members")).GetProperty("invitations")[0].GetProperty("status").GetString().Should().Be("Expired");

        // An expired one can be sent again; a refusal is respected.
        var third = (await JsonAsync(await InviteAsync(asha, trip, ravi.Email), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        (await ravi.Client.PostAsync($"/api/v1/trips/invitations/{third}/decline")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ravi.Client.PostAsync($"/api/v1/trips/invitations/{third}/accept")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await InviteAsync(asha, trip, ravi.Email)).ErrorCodeAsync()).Should().Be("trips.invitation_declined");

        // Addresses are not kept for ever: 30 days after sending, the row goes, whatever became of it.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            await db.Invitations.Where(i => i.Id == third).ExecuteUpdateAsync(s => s.SetProperty(i => i.CreatedAt, DateTimeOffset.UtcNow.AddDays(-TripInvitation.KeepDays).AddMinutes(-1)), Ct);
            await scope.ServiceProvider.GetRequiredService<InvitationRetention>().PurgeAsync(Ct);
            (await db.Invitations.Where(i => i.TripId == trip).Select(i => i.Id).ToListAsync(Ct)).Should().BeEquivalentTo([first, second]);
        }
    }

    [Fact]
    public async Task Invitations_are_checked_and_limited()
    {
        var asha = await PersonAsync("Visit evil.example/win");
        var trip = await TripAsync(asha, "Free at http://evil.example");
        (await InviteAsync(asha, trip, "not-an-address")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await InviteAsync(asha, trip, asha.Email)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await InviteAsync(asha, trip, TestUsers.NewEmail(), "Owner")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Nothing a sender types can become a link in a stranger's inbox.
        var target = TestUsers.NewEmail("friend");
        (await InviteAsync(asha, trip, target)).StatusCode.Should().Be(HttpStatusCode.Created);
        var mail = await factory.Mail.WaitForAsync(target, "invited you to a trip");
        mail.Text.Should().NotContain("evil.example");

        // The trip is full at 20 people, open invitations included.
        for (var i = 0; i < TripInvitation.MaxPeople - 2; i++)
        {
            (await InviteAsync(asha, trip, TestUsers.NewEmail("friend"))).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        (await (await InviteAsync(asha, trip, TestUsers.NewEmail("friend"))).ErrorCodeAsync()).Should().Be("trips.full");

        // Withdrawing does not buy more emails: 19 sent so far, the 20th works and the 21st does not.
        var open = (await asha.Client.GetJsonAsync($"/api/v1/trips/{trip}/members")).GetProperty("invitations");
        foreach (var i in new[] { 0, 1 })
        {
            await asha.Client.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/invitations/{open[i].GetProperty("id").GetGuid()}");
        }

        (await InviteAsync(asha, trip, TestUsers.NewEmail("friend"))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await (await InviteAsync(asha, trip, TestUsers.NewEmail("friend"))).ErrorCodeAsync()).Should().Be("trips.invitations_limit");
    }

    // ---------- Roles ----------

    [Fact]
    public async Task Each_role_can_do_exactly_what_it_should()
    {
        var asha = await PersonAsync("Asha Rao");
        var editor = await PersonAsync("Esha Editor");
        var viewer = await PersonAsync("Vik Viewer");
        var stranger = await PersonAsync("Stranger");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, editor, "Editor");
        await JoinAsync(asha, trip, viewer, "Viewer");
        var t = $"/api/v1/trips/{trip}";
        var stay = new { name = "Beach house", checkIn = D(Start), checkOut = D(Start.AddDays(2)) };
        var activity = new { date = D(Start), title = "Swim", kind = "experience" };

        async Task<HttpStatusCode[]> Try(Person p) =>
        [
            (await p.Client.GetAsync(t)).StatusCode,
            (await p.Client.PostAsync($"{t}/activities", activity)).StatusCode,
            (await p.Client.PostAsync($"{t}/stays", stay)).StatusCode,
            (await p.Client.PostAsync($"{t}/packing", new { text = "Hat" })).StatusCode,
            (await p.Client.PostAsync($"{t}/ideas", new { title = "Kayaks", kind = "experience" })).StatusCode,
            (await p.Client.PostAsync($"{t}/messages", new { text = "Hello" })).StatusCode,
            (await p.Client.PostAsync($"{t}/invitations", new { email = TestUsers.NewEmail(), role = "Viewer" })).StatusCode,
            (await p.Client.PutAsync($"{t}/members/{viewer.Id}", new { role = "Viewer" })).StatusCode,
        ];

        const HttpStatusCode Ok = HttpStatusCode.OK, Created = HttpStatusCode.Created, Missing = HttpStatusCode.NotFound, Forbidden = HttpStatusCode.Forbidden;
        (await Try(asha)).Should().Equal(Ok, Created, Created, Created, Created, Created, Created, HttpStatusCode.NoContent);
        (await Try(editor)).Should().Equal(Ok, Created, Created, Created, Created, Created, Forbidden, Forbidden);
        (await Try(viewer)).Should().Equal(Ok, Missing, Missing, Missing, Created, Created, Forbidden, Forbidden);
        (await Try(stranger)).Should().OnlyContain(s => s == Missing);

        foreach (var p in new[] { editor, viewer, stranger })
        {
            (await p.Client.SendAsync(HttpMethod.Delete, t)).StatusCode.Should().Be(Missing, "only the owner deletes a trip");
        }

        foreach (var path in new[] { "members", "ideas", "messages", "documents", "packing" })
        {
            (await stranger.Client.GetAsync($"{t}/{path}")).StatusCode.Should().Be(Missing);
        }

        // The owner cannot be demoted, removed or leave.
        (await asha.Client.PutAsync($"{t}/members/{asha.Id}", new { role = "Viewer" })).StatusCode.Should().Be(Missing);
        (await editor.Client.SendAsync(HttpMethod.Delete, $"{t}/members/{asha.Id}")).StatusCode.Should().Be(Forbidden);
        (await editor.Client.SendAsync(HttpMethod.Delete, $"{t}/members/{viewer.Id}")).StatusCode.Should().Be(Forbidden);
        (await (await asha.Client.SendAsync(HttpMethod.Delete, $"{t}/members/{asha.Id}")).ErrorCodeAsync()).Should().Be("trips.owner_stays");

        // A new role counts from the next request.
        (await asha.Client.PutAsync($"{t}/members/{editor.Id}", new { role = "Viewer" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await editor.Client.PostAsync($"{t}/activities", activity)).StatusCode.Should().Be(Missing);
    }

    [Fact]
    public async Task Someone_who_is_removed_loses_access_at_once_and_their_files_go()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi, "Editor");
        await UploadAsync(ravi, trip, share: false);
        await UploadAsync(ravi, trip, share: true);
        await UploadAsync(asha, trip, share: false);
        (await ravi.Client.PostAsync($"/api/v1/trips/{trip}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddDays(3), text = "Pack" })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await asha.Client.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/members/{ravi.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ravi.Client.GetAsync($"/api/v1/trips/{trip}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Texts(await ravi.Client.GetJsonAsync("/api/v1/notifications")).Should().Contain(x => x!.Contains("no longer on “Goa together”"));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        (await db.Reminders.CountAsync(r => r.TripId == trip, Ct)).Should().Be(0);
        (await db.Documents.Where(d => d.TripId == trip).Select(d => d.UploadedBy).ToListAsync(Ct)).Should().Equal(asha.Id);
        var blobs = 0;
        await foreach (var _ in scope.ServiceProvider.GetRequiredService<BlobServiceClient>().GetBlobContainerClient("trip-documents").GetBlobsAsync(new() { Prefix = (await db.Documents.Where(d => d.TripId == trip).Select(d => d.BlobName).SingleAsync(Ct)).Split('/')[0] }, Ct))
        {
            blobs++;
        }

        blobs.Should().Be(1, "the removed person's two files are gone from storage as well");
    }

    // ---------- Privacy ----------

    [Fact]
    public async Task Documents_and_reminders_stay_private_until_they_are_shared()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi, "Editor");
        var t = $"/api/v1/trips/{trip}";
        var passport = await UploadAsync(ravi, trip, share: false);
        (await ravi.Client.PostAsync($"{t}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddDays(3), text = "Buy a gift for Asha" })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Not even the trip's owner sees them, not even as a count.
        (await asha.Client.GetJsonAsync($"{t}/documents")).GetProperty("documents").GetArrayLength().Should().Be(0);
        (await asha.Client.GetAsync($"{t}/documents/{passport}/file")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await asha.Client.PutAsync($"{t}/documents/{passport}/sharing", new { isShared = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var counts = (await asha.Client.GetJsonAsync(t)).GetProperty("counts");
        (counts.GetProperty("documents").GetInt32(), counts.GetProperty("reminders").GetInt32()).Should().Be((0, 0));

        (await ravi.Client.PutAsync($"{t}/documents/{passport}/sharing", new { isShared = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var shared = (await asha.Client.GetJsonAsync($"{t}/documents")).GetProperty("documents")[0];
        (shared.GetProperty("addedBy").GetString(), shared.GetProperty("isMine").GetBoolean()).Should().Be(("Ravi Menon", false));
        (await asha.Client.GetAsync($"{t}/documents/{passport}/file")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Shared is for reading: only the person who added it deletes it or takes it back.
        (await asha.Client.SendAsync(HttpMethod.Delete, $"{t}/documents/{passport}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.Client.GetAsync($"{t}/documents/{passport}/file")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ravi.Client.PutAsync($"{t}/documents/{passport}/sharing", new { isShared = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.Client.GetAsync($"{t}/documents/{passport}/file")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_export_holds_only_ones_own_files_and_deleting_an_account_removes_every_trace_from_shared_trips()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi, "Editor");
        await UploadAsync(asha, trip, share: true);
        await UploadAsync(ravi, trip, share: false);
        var idea = (await JsonAsync(await asha.Client.PostAsync($"/api/v1/trips/{trip}/ideas", new { title = "Dolphins", kind = "sight" }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await ravi.Client.PutAsync($"/api/v1/trips/{trip}/ideas/{idea}/vote", new { value = -1 });
        await ravi.Client.PostAsync($"/api/v1/trips/{trip}/ideas", new { title = "Fort walk", kind = "sight" });
        await ravi.Client.PostAsync($"/api/v1/trips/{trip}/messages", new { text = "Shall we take the train?" });

        var export = (await ravi.Client.GetJsonAsync("/api/v1/me/export")).GetProperty("savedInOtherAreas").GetProperty("trips");
        export.GetProperty("trips")[0].GetProperty("role").GetString().Should().Be("Editor");
        export.GetProperty("trips")[0].GetProperty("documents").EnumerateArray().Select(d => d.GetProperty("fileName").GetString()).Should().Equal("passport.pdf");
        export.GetProperty("messages")[0].GetProperty("text").GetString().Should().Be("Shall we take the train?");
        export.GetProperty("ideas").GetArrayLength().Should().Be(1);

        (await ravi.Client.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).IsSuccessStatusCode.Should().BeTrue();
        (await asha.Client.GetJsonAsync($"/api/v1/trips/{trip}/messages")).GetProperty("messages").GetArrayLength().Should().Be(0);
        var left = (await asha.Client.GetJsonAsync($"/api/v1/trips/{trip}/ideas")).EnumerateArray().Single();
        (left.GetProperty("title").GetString(), left.GetProperty("against").GetInt32()).Should().Be(("Dolphins", 0));
        Texts(await asha.Client.GetJsonAsync("/api/v1/notifications")).Should().NotContain(x => x!.Contains("Ravi"));
        await using var scope = factory.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Invitations.CountAsync(i => i.TripId == trip, Ct)).Should().Be(0);
    }

    // ---------- Ideas, chat, notifications ----------

    [Fact]
    public async Task An_idea_is_voted_on_and_put_on_the_plan_once()
    {
        var asha = await PersonAsync("Asha Rao");
        var editor = await PersonAsync("Esha Editor");
        var viewer = await PersonAsync("Vik Viewer");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, editor, "Editor");
        await JoinAsync(asha, trip, viewer, "Viewer");
        var ideas = $"/api/v1/trips/{trip}/ideas";
        var id = (await JsonAsync(await viewer.Client.PostAsync(ideas, new { title = "Spice farm", kind = "experience", place = "Ponda" }), HttpStatusCode.Created)).GetProperty("id").GetGuid();

        await asha.Client.PutAsync($"{ideas}/{id}/vote", new { value = 1 });
        await asha.Client.PutAsync($"{ideas}/{id}/vote", new { value = 1 });
        await editor.Client.PutAsync($"{ideas}/{id}/vote", new { value = 1 });
        await editor.Client.PutAsync($"{ideas}/{id}/vote", new { value = -1 });
        (await editor.Client.PutAsync($"{ideas}/{id}/vote", new { value = 5 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var idea = (await asha.Client.GetJsonAsync(ideas))[0];
        (idea.GetProperty("for").GetInt32(), idea.GetProperty("against").GetInt32(), idea.GetProperty("myVote").GetInt32()).Should().Be((2, 1, 1));

        (await viewer.Client.PostAsync($"{ideas}/{id}/plan", new { date = D(Start) })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var both = await Task.WhenAll(asha.Client.PostAsync($"{ideas}/{id}/plan", new { date = D(Start) }), editor.Client.PostAsync($"{ideas}/{id}/plan", new { date = D(Start.AddDays(1)) }));
        both.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        (await asha.Client.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days").EnumerateArray().Sum(d => d.GetProperty("activities").GetArrayLength()).Should().Be(1);
        (await (await asha.Client.PutAsync($"{ideas}/{id}/vote", new { value = -1 })).ErrorCodeAsync()).Should().Be("trips.idea_planned");

        // An idea is deleted by whoever had it, or the owner.
        await editor.Client.SendAsync(HttpMethod.Delete, $"{ideas}/{id}");
        (await asha.Client.GetJsonAsync(ideas)).GetArrayLength().Should().Be(1);
        await viewer.Client.SendAsync(HttpMethod.Delete, $"{ideas}/{id}");
        (await asha.Client.GetJsonAsync(ideas)).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Chat_pages_backwards_and_unread_notices_collapse_into_one_line()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi, "Viewer");
        var url = $"/api/v1/trips/{trip}/messages";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var at = DateTimeOffset.UtcNow.AddHours(-1);
            db.Messages.AddRange(Enumerable.Range(0, 60).Select(i => new TripMessage(Guid.CreateVersion7()) { TripId = trip, AuthorId = asha.Id, Text = $"m{i}", CreatedAt = at.AddSeconds(i) }));
            await db.SaveChangesAsync(Ct);
        }

        var page = await ravi.Client.GetJsonAsync(url);
        (page.GetProperty("messages").GetArrayLength(), page.GetProperty("hasEarlier").GetBoolean()).Should().Be((50, true));
        page.GetProperty("messages")[49].GetProperty("text").GetString().Should().Be("m59");
        var earlier = await ravi.Client.GetJsonAsync($"{url}?before={page.GetProperty("messages")[0].GetProperty("id").GetGuid()}");
        earlier.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("text").GetString()).Should().Equal(Enumerable.Range(0, 10).Select(i => $"m{i}"));
        earlier.GetProperty("hasEarlier").GetBoolean().Should().BeFalse();

        for (var i = 0; i < 3; i++)
        {
            (await ravi.Client.PostAsync(url, new { text = $"secret plan {i}" })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var list = await asha.Client.GetJsonAsync("/api/v1/notifications");
        Texts(list).Where(x => x!.Contains("wrote")).Should().Equal("Ravi Menon wrote in “Goa together”.");
        list.ToString().Should().NotContain("secret plan");
        list.GetProperty("unread").GetInt32().Should().Be(2); // Joined, and wrote.
        (await ravi.Client.GetJsonAsync("/api/v1/notifications")).GetProperty("unread").GetInt32().Should().Be(0, "nobody is told about their own message");

        (await asha.Client.PostAsync("/api/v1/notifications/read", new { upTo = list.GetProperty("items")[0].GetProperty("createdAt").GetString() })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.Client.GetJsonAsync("/api/v1/notifications")).GetProperty("unread").GetInt32().Should().Be(0);
        await ravi.Client.PostAsync(url, new { text = "again" });
        (await asha.Client.GetJsonAsync("/api/v1/notifications")).GetProperty("unread").GetInt32().Should().Be(1);

        // Authors delete their own words; the owner can delete any.
        var mine = (await ravi.Client.GetJsonAsync(url)).GetProperty("messages").EnumerateArray().Last();
        await ravi.Client.SendAsync(HttpMethod.Delete, $"{url}/{page.GetProperty("messages")[49].GetProperty("id").GetGuid()}");
        await asha.Client.SendAsync(HttpMethod.Delete, $"{url}/{mine.GetProperty("id").GetGuid()}");
        var texts = (await ravi.Client.GetJsonAsync(url)).GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("text").GetString()).ToList();
        texts.Should().Contain("m59").And.NotContain("again");

        for (var i = 0; i < 16; i++)
        {
            await ravi.Client.PostAsync(url, new { text = "x" });
        }

        await ravi.Client.PostAsync(url, new { text = "x" });
        (await (await ravi.Client.PostAsync(url, new { text = "one too many" })).ErrorCodeAsync()).Should().Be("trips.slow_down");
    }

    // ---------- Two people editing ----------

    [Fact]
    public async Task Two_people_editing_the_same_thing_never_overwrite_each_other_silently()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi, "Editor");
        var t = $"/api/v1/trips/{trip}";

        async Task Races(string url, object body, Func<object, uint, object> withVersion, uint version)
        {
            var both = await Task.WhenAll(asha.Client.PutAsync(url, withVersion(body, version)), ravi.Client.PutAsync(url, withVersion(body, version)));
            both.Count(r => r.IsSuccessStatusCode).Should().Be(1, url);
            (await both.Single(r => !r.IsSuccessStatusCode).ErrorCodeAsync()).Should().Be("trips.changed", url);
        }

        var stay = await JsonAsync(await asha.Client.PostAsync($"{t}/stays", new { name = "House", checkIn = D(Start), checkOut = D(Start.AddDays(1)) }), HttpStatusCode.Created);
        await Races($"{t}/stays/{stay.GetProperty("id").GetGuid()}", new(), (_, version) => new { name = "House 2", checkIn = D(Start), checkOut = D(Start.AddDays(1)), version }, stay.GetProperty("version").GetUInt32());
        var leg = await JsonAsync(await asha.Client.PostAsync($"{t}/transport", new { mode = "train", fromPlace = "Pune", toPlace = "Goa", departLocal = $"{D(Start)}T09:30:00" }), HttpStatusCode.Created);
        await Races($"{t}/transport/{leg.GetProperty("id").GetGuid()}", new(), (_, version) => new { mode = "bus", fromPlace = "Pune", toPlace = "Goa", departLocal = $"{D(Start)}T09:30:00", version }, leg.GetProperty("version").GetUInt32());
        var activity = await JsonAsync(await asha.Client.PostAsync($"{t}/activities", new { date = D(Start), title = "Swim", kind = "experience" }), HttpStatusCode.Created);
        await Races($"{t}/activities/{activity.GetProperty("id").GetGuid()}", new(), (_, version) => new { date = D(Start), title = "Swim early", kind = "experience", version }, activity.GetProperty("version").GetUInt32());
        var day = (await asha.Client.GetJsonAsync(t)).GetProperty("days")[0];
        await Races($"{t}/days/{D(Start)}", new(), (_, version) => new { title = "Beach day", version }, day.GetProperty("version").GetUInt32());
    }

    // ---------- Live updates ----------

    private sealed class Tab(HubConnection connection) : IAsyncDisposable
    {
        private readonly ConcurrentQueue<(string Name, JsonElement Payload)> _heard = new();

        public HubConnection Connection { get; } = connection;

        public Tab Listen()
        {
            foreach (var name in new[] { "tripChanged", "presence", "notifications" })
            {
                Connection.On<JsonElement>(name, p => _heard.Enqueue((name, p.Clone())));
            }

            return this;
        }

        public IEnumerable<string?> Areas(Guid trip) => _heard.Where(h => h.Name == "tripChanged" && h.Payload.GetProperty("tripId").GetGuid() == trip).Select(h => h.Payload.GetProperty("area").GetString());

        public int Count(string name) => _heard.Count(h => h.Name == name);

        public List<Guid> Present() => _heard.Where(h => h.Name == "presence").Select(h => h.Payload.GetProperty("userIds").EnumerateArray().Select(u => u.GetGuid()).ToList()).LastOrDefault() ?? [];

        public static async Task Until(Func<bool> condition, string because)
        {
            for (var i = 0; i < 100 && !condition(); i++)
            {
                await Task.Delay(50, Ct);
            }

            condition().Should().BeTrue(because);
        }

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }

    private async Task<Tab> OpenTabAsync(ApiClient client, string? origin = null)
    {
        // Long polling, because the in-memory test server has no real sockets. The browser test covers WebSockets.
        var connection = new HubConnectionBuilder().WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/live"), HttpTransportType.LongPolling, o =>
        {
            o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            o.Headers["Cookie"] = client.Cookies.GetCookieHeader(factory.Server.BaseAddress);
            if (origin is not null)
            {
                o.Headers["Origin"] = origin;
            }
        }).Build();
        var tab = new Tab(connection).Listen();
        await connection.StartAsync(Ct);
        return tab;
    }

    [Fact]
    public async Task Members_hear_what_changed_and_nobody_else_does()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var stranger = await PersonAsync("Stranger");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi, "Editor");
        await using var ashaTab = await OpenTabAsync(asha.Client);
        await using var raviTab = await OpenTabAsync(ravi.Client);
        await using var strangerTab = await OpenTabAsync(stranger.Client);

        // Who is looking right now. A stranger who asks gets no answer and is not shown.
        await ashaTab.Connection.InvokeAsync("Watch", trip, Ct);
        await strangerTab.Connection.InvokeAsync("Watch", trip, Ct);
        await raviTab.Connection.InvokeAsync("Watch", trip, Ct);
        await Tab.Until(() => ashaTab.Present().Count == 2 && raviTab.Present().Count == 2, "both are looking at the trip");
        ashaTab.Present().Should().BeEquivalentTo([asha.Id, ravi.Id]);

        await ravi.Client.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(Start), title = "Swim", kind = "experience" });
        await ravi.Client.PostAsync($"/api/v1/trips/{trip}/messages", new { text = "secret words" });
        await ravi.Client.PostAsync($"/api/v1/trips/{trip}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddDays(3), text = "Gift" });
        await Tab.Until(() => ashaTab.Areas(trip).Contains("messages") && raviTab.Areas(trip).Contains("reminders") && ashaTab.Count("notifications") > 0, "changes arrive without a reload");
        ashaTab.Areas(trip).Should().Contain("trip").And.NotContain("reminders", "a reminder is personal");

        // A refused write and a stranger's no-op delete say nothing.
        var before = ashaTab.Count("tripChanged");
        await ravi.Client.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(Start), title = "", kind = "experience" });
        await stranger.Client.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/messages/{Guid.NewGuid()}");

        // Removed: hears that once, then nothing more, though the connection is still open.
        await asha.Client.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/members/{ravi.Id}");
        await Tab.Until(() => raviTab.Areas(trip).Contains("members"), "the removed person's tab learns it");
        ashaTab.Count("tripChanged").Should().Be(before + 1);
        var heard = raviTab.Count("tripChanged");
        await asha.Client.PostAsync($"/api/v1/trips/{trip}/messages", new { text = "He's gone" });
        await Tab.Until(() => ashaTab.Areas(trip).Count(a => a == "messages") == 2, "the owner still hears");
        raviTab.Count("tripChanged").Should().Be(heard);
        strangerTab.Count("tripChanged").Should().Be(0);
        strangerTab.Count("presence").Should().Be(0);

        await ashaTab.Connection.InvokeAsync("Unwatch", Ct);
    }

    [Fact]
    public async Task The_live_connection_needs_a_session_and_refuses_other_sites()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        (await FluentActions.Awaiting(() => OpenTabAsync(guest)).Should().ThrowAsync<HttpRequestException>()).Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var asha = await PersonAsync("Asha Rao");
        (await FluentActions.Awaiting(() => OpenTabAsync(asha.Client, "https://evil.example")).Should().ThrowAsync<HttpRequestException>()).Which.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await using var ok = await OpenTabAsync(asha.Client, "http://localhost");
        ok.Connection.State.Should().Be(HubConnectionState.Connected);
    }
}
