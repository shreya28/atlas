using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Persistence;
using Atlas.AI.Registry;
using Atlas.AI.Retrieval;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atlas.IntegrationTests;

/// <summary>The search index (AI-M7) on real PostgreSQL with pgvector: whose text is found, what is forgotten, and a change of model.</summary>
public sealed class SearchTests(AtlasApiFactory factory, ITestOutputHelper output)
{
    private const string Today = "2026-03-14";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Stands in for the local model: texts about the same thing are close, whatever words they use.</summary>
    private sealed class FakeModel : IAiProvider, IEmbeddingGenerator<string, Embedding<float>>
    {
        private static readonly string[][] Topics = [["beach", "shore", "sand", "sea"], ["temple", "shrine", "gopuram"], ["food", "dosa", "meal", "lunch"], ["mountain", "peak", "summit"]];

        public string Name => "Ollama";

        public bool Down { get; set; }

        /// <summary>The model refuses any text with this in it.</summary>
        public string? Refuses { get; set; }

        public Func<Task>? BeforeAnswer { get; set; }

        public List<(string Model, string Text)> Seen { get; } = [];

        public IChatClient GetChatClient(string modelId) => throw new NotSupportedException();

        public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId) => this;

        public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (Down)
            {
                throw new AiProviderException(AiErrorCategory.Transient, "Down.");
            }

            var texts = values.ToList();
            if (Refuses is not null && texts.Any(t => t.Contains(Refuses, StringComparison.Ordinal)))
            {
                throw new AiProviderException(AiErrorCategory.InvalidRequest, "Too long.");
            }

            lock (Seen)
            {
                Seen.AddRange(texts.Select(t => (options!.ModelId!, t)));
            }

            if (BeforeAnswer is not null)
            {
                await BeforeAnswer();
            }

            return new(texts.Select(t => new Embedding<float>(Vector(options!.ModelId!, t))));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private static float[] Vector(string model, string text)
        {
            var vector = new float[768];
            var offset = model == "new-model" ? 100 : 0; // Another model, another space.
            for (var i = 0; i < Topics.Length; i++)
            {
                vector[offset + i] = Topics[i].Count(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
            }

            // What is about none of the topics is close to nothing else. The fingerprint is the same in every run and spread over
            // 256 dimensions: with one slot for each text, two different texts sometimes shared it and looked the same.
            var length = vector.Sum() == 0 ? 1f : 0.1f;
            var print = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            for (var bit = 0; bit < 256; bit++)
            {
                vector[offset + 200 + bit] = ((print[bit / 8] >> (bit % 8)) & 1) == 1 ? length / 16 : -length / 16;
            }

            return vector;
        }
    }

    private sealed class Models : IModelRegistry
    {
        public List<ModelRecord> All { get; } = [Embedding("old-model", 10)];

        public static ModelRecord Embedding(string id, int priority) =>
            new() { Provider = "Ollama", ModelId = id, EmbeddingDimension = 768, FreeTierEligible = true, Priority = priority };

        public Task<IReadOnlyList<ModelRecord>> GetModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ModelRecord>>([.. All]);
    }

    private sealed record Person(ApiClient Client, Guid Id);

    private sealed class Stage(WebApplicationFactory<Program> host, FakeModel model, Models models) : IAsyncDisposable
    {
        public WebApplicationFactory<Program> Host => host;

        public FakeModel Model => model;

        public Models Models => models;

        public async Task<bool> IndexAsync()
        {
            await using var scope = host.Services.CreateAsyncScope();
            var indexer = scope.ServiceProvider.GetRequiredService<SearchIndexer>();
            await indexer.ApplyChangesAsync(Ct);
            return await indexer.EmbedMissingAsync(Ct);
        }

        public async Task ReconcileAsync()
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<SearchIndexer>().ReconcileAsync(Ct);
        }

        public async Task<T> DbAsync<T>(Func<AiDbContext, Task<T>> read)
        {
            await using var scope = host.Services.CreateAsyncScope();
            return await read(scope.ServiceProvider.GetRequiredService<AiDbContext>());
        }

        public async Task<SearchHits> FindAsync(SearchQuery query)
        {
            await using var scope = host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISearchIndex>().SearchAsync(query, Ct);
        }

        public ValueTask DisposeAsync() => host.DisposeAsync();
    }

    private Stage Start(Action<IServiceCollection>? more = null)
    {
        var (model, models) = (new FakeModel(), new Models());
        var host = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Ai:Providers:Ollama:Enabled", "true");
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IAiProvider>();
                s.AddSingleton<IAiProvider>(model);
                s.RemoveAll<IModelRegistry>();
                s.AddSingleton<IModelRegistry>(models);
                more?.Invoke(s);
            });
        });
        return new(host, model, models);
    }

    private async Task<Person> PersonAsync(Stage stage, string name)
    {
        var (_, email, id) = await TestUsers.SignedInAsync(factory, name);
        var client = new ApiClient(stage.Host.CreateDefaultClient(new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler()));
        await client.RefreshCsrfAsync();
        (await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        return new(client, id);
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> JournalAsync(Person person, string title = "South") =>
        await IdAsync(await person.Client.PostAsync("/api/v1/journals", new { title, visibility = "private" }));

    private static async Task<Guid> EntryAsync(Person person, Guid journal, string title, string body, string? place = null) =>
        await IdAsync(await person.Client.PostAsync($"/api/v1/journals/{journal}/entries", new { title, body, date = Today, place }));

    private static async Task<(List<Guid> Ids, bool ByMeaning, JsonElement Raw)> SearchAsync(Person person, string text)
    {
        var response = await person.Client.PostAsync("/api/v1/memories/search", new { text });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
        var ids = json.GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("entry").ValueKind == JsonValueKind.Null ? i.GetProperty("media") : i.GetProperty("entry")).GetProperty("id").GetGuid()).ToList();
        return (ids, json.GetProperty("byMeaning").GetBoolean(), json);
    }

    private static Task<int> StoredForAsync(Stage stage, Guid owner) => stage.DbAsync(db => db.Documents.CountAsync(d => d.OwnerId == owner, Ct));

    [Fact]
    public async Task Entries_are_found_by_words_and_by_meaning_and_only_by_their_owner()
    {
        await using var stage = Start();
        var (asha, ravi) = (await PersonAsync(stage, "Asha"), await PersonAsync(stage, "Ravi"));
        var journal = await JournalAsync(asha);
        var shore = await EntryAsync(asha, journal, "Evening", "We walked along the shore until dark.", "Palolem");
        var temple = await EntryAsync(asha, journal, "Morning", "The gopuram was covered in scaffolding.", "Madurai");
        // The best possible match for the same question, but somebody else's.
        var others = await EntryAsync(ravi, await JournalAsync(ravi), "Beach beach beach", "Beach, sand, sea and shore. My secret beach.", "Palolem");
        (await stage.IndexAsync()).Should().BeTrue();

        var (byMeaning, usedMeaning, raw) = await SearchAsync(asha, "at the beach");
        byMeaning.Should().Equal(shore);
        usedMeaning.Should().BeTrue();
        raw.GetRawText().Should().NotContain("secret").And.Contain("We walked along the shore");
        (await SearchAsync(asha, "scaffolding")).Ids.Should().Equal(temple);
        (await SearchAsync(asha, "March 2026")).Ids.Should().BeEquivalentTo([shore, temple], "the date can be asked for in words");
        (await SearchAsync(asha, "mountain summit")).Ids.Should().BeEmpty("nothing is about that");
        (await SearchAsync(ravi, "beach")).Ids.Should().Equal(others);

        // Straight at the index: a question without an owner is about published things only.
        var open = await stage.FindAsync(new("beach shore gopuram", ["journal", "media", "place"], null, 50));
        open.Hits.Should().OnlyContain(h => h.Source == "place");
        (await stage.FindAsync(new("beach", ["journal"], Guid.NewGuid(), 50))).Hits.Should().BeEmpty();
    }

    [Fact]
    public async Task Nothing_shared_by_others_is_searched_and_signing_in_is_needed()
    {
        await using var stage = Start();
        var asha = await PersonAsync(stage, "Asha");
        (await asha.Client.PostAsync("/api/v1/memories/search", new { text = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await asha.Client.PostAsync("/api/v1/memories/search", new { text = new string('a', 201) })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await asha.Client.PostAsync("/api/v1/memories/search", new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SearchAsync(asha, "anything '); DROP TABLE ai.chunks; -- & | ! :* <->")).Ids.Should().BeEmpty();
        using var guest = stage.Host.CreateClient();
        (await guest.PostAsync("/api/v1/memories/search", null, Ct)).StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Changes_and_deletions_reach_the_index()
    {
        await using var stage = Start();
        var asha = await PersonAsync(stage, "Asha");
        var journal = await JournalAsync(asha, "Konkan");
        var entry = await EntryAsync(asha, journal, "One", "Zanzibarite pebbles.");
        var other = await EntryAsync(asha, journal, "Two", "Quokkaesque smiles.");
        await stage.IndexAsync();
        (await SearchAsync(asha, "zanzibarite")).Ids.Should().Equal(entry);

        var version = (await asha.Client.GetJsonAsync($"/api/v1/journals/{journal}")).GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == entry).GetProperty("version").GetUInt32();
        (await asha.Client.PutAsync($"/api/v1/journals/{journal}/entries/{entry}", new { title = "One", body = "Something else.", date = Today, version })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await stage.IndexAsync();
        (await SearchAsync(asha, "zanzibarite")).Ids.Should().BeEmpty();

        // A new name for the journal is part of what its entries say.
        var journalVersion = (await asha.Client.GetJsonAsync($"/api/v1/journals/{journal}")).GetProperty("version").GetUInt32();
        (await asha.Client.PutAsync($"/api/v1/journals/{journal}", new { title = "Malabar", visibility = "private", version = journalVersion })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await stage.IndexAsync();
        (await SearchAsync(asha, "malabar")).Ids.Should().BeEquivalentTo([entry, other]);
        (await SearchAsync(asha, "konkan")).Ids.Should().BeEmpty();

        // Deleting takes effect in the index at once, without waiting for the worker.
        (await asha.Client.DeleteAsync($"/api/v1/journals/{journal}/entries/{entry}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StoredForAsync(stage, asha.Id)).Should().Be(1);
        (await asha.Client.DeleteAsync($"/api/v1/journals/{journal}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StoredForAsync(stage, asha.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Somebody_elses_delete_request_changes_nothing()
    {
        await using var stage = Start();
        var (asha, ravi) = (await PersonAsync(stage, "Asha"), await PersonAsync(stage, "Ravi"));
        var journal = await JournalAsync(asha);
        var entry = await EntryAsync(asha, journal, "Mine", "Petrichor everywhere.");
        await stage.IndexAsync();

        await ravi.Client.DeleteAsync($"/api/v1/journals/{journal}/entries/{entry}");
        await ravi.Client.DeleteAsync($"/api/v1/journals/{journal}");

        (await SearchAsync(asha, "petrichor")).Ids.Should().Equal(entry);
    }

    [Fact]
    public async Task Erasing_a_person_leaves_nothing_behind_even_while_the_index_is_busy()
    {
        await using var stage = Start();
        var asha = await PersonAsync(stage, "Asha");
        var journal = await JournalAsync(asha);
        await EntryAsync(asha, journal, "One", "Our shore.");
        await stage.IndexAsync();
        await EntryAsync(asha, journal, "Two", "Our temple.");

        // The account goes while the model is still working on the new entry.
        var erased = false;
        stage.Model.BeforeAnswer = async () =>
        {
            stage.Model.BeforeAnswer = null;
            await using var scope = stage.Host.Services.CreateAsyncScope();
            foreach (var contributor in scope.ServiceProvider.GetServices<Atlas.SharedKernel.Privacy.IPersonalDataContributor>().Where(c => c.Section == "memories"))
            {
                await contributor.EraseAsync(asha.Id, Ct);
                erased = true;
            }
        };
        await stage.IndexAsync();
        await stage.ReconcileAsync();

        erased.Should().BeTrue();
        (await StoredForAsync(stage, asha.Id)).Should().Be(0);
        (await stage.DbAsync(db => db.Chunks.CountAsync(c => !db.Documents.Any(d => d.Id == c.DocumentId), Ct))).Should().Be(0);
        (await stage.DbAsync(db => db.Vectors.CountAsync(v => !db.Chunks.Any(c => c.Id == v.ChunkId), Ct))).Should().Be(0);
    }

    [Fact]
    public async Task Words_still_work_without_the_model_and_the_answer_says_so()
    {
        await using var stage = Start();
        var asha = await PersonAsync(stage, "Asha");
        var journal = await JournalAsync(asha);
        var early = await EntryAsync(asha, journal, "Early", "Shore walk with mangosteens.");
        await stage.IndexAsync();

        stage.Model.Down = true;
        var late = await EntryAsync(asha, journal, "Late", "More mangosteens for São João.");
        (await stage.IndexAsync()).Should().BeFalse("the vector has to wait");

        var (ids, byMeaning, _) = await SearchAsync(asha, "mangosteens");
        ids.Should().BeEquivalentTo([early, late]);
        byMeaning.Should().BeFalse();
        (await SearchAsync(asha, "sao joao")).Ids.Should().Equal(late);
        (await SearchAsync(asha, "beach")).Ids.Should().BeEmpty("that would need the model");
    }

    [Fact]
    public async Task One_text_the_model_refuses_does_not_hold_up_the_others()
    {
        await using var stage = Start();
        var asha = await PersonAsync(stage, "Asha");
        var journal = await JournalAsync(asha);
        stage.Model.Refuses = "unspeakable";
        var refused = await EntryAsync(asha, journal, "Bad", "An unspeakable shore.");
        var good = await EntryAsync(asha, journal, "Good", "A lovely shore.");

        (await stage.IndexAsync()).Should().BeTrue();
        (await SearchAsync(asha, "beach")).Ids.Should().Equal(good);
        (await SearchAsync(asha, "unspeakably")).Ids.Should().NotContain(good).And.Subject.Should().BeSubsetOf([refused]);
    }

    [Fact]
    public async Task The_comparison_finds_what_was_missed()
    {
        await using var stage = Start();
        var asha = await PersonAsync(stage, "Asha");
        var journal = await JournalAsync(asha);
        var entry = await EntryAsync(asha, journal, "One", "Serendipitous detours.");
        stage.Host.Services.GetRequiredService<ChangeQueue>().TakeAll(); // As if the API had been restarted.
        await stage.DbAsync(db => db.Database.ExecuteSqlAsync(
            $"INSERT INTO ai.documents (id, source, item_id, owner_id, stamp, indexed_at) VALUES ({Guid.CreateVersion7()}, 'journal', {Guid.NewGuid()}, {asha.Id}, 'gone', now()), ({Guid.CreateVersion7()}, 'retired', {Guid.NewGuid()}, {asha.Id}, 'gone', now())", Ct));

        await stage.ReconcileAsync();

        (await StoredForAsync(stage, asha.Id)).Should().Be(1, "what no longer exists is dropped");
        (await SearchAsync(asha, "serendipitous")).Ids.Should().Equal(entry);
        var before = await stage.DbAsync(db => db.Documents.Where(d => d.ItemId == entry).Select(d => d.Id).SingleAsync(Ct));
        await stage.ReconcileAsync();
        (await stage.DbAsync(db => db.Documents.Where(d => d.ItemId == entry).Select(d => d.Id).SingleAsync(Ct))).Should().Be(before, "what is right is left alone");
    }

    [Fact]
    public async Task A_new_model_takes_over_only_when_every_passage_has_its_vector()
    {
        await using var stage = Start();
        var asha = await PersonAsync(stage, "Asha");
        var journal = await JournalAsync(asha);
        var entries = new List<Guid>();
        for (var i = 0; i < 12; i++)
        {
            entries.Add(await EntryAsync(asha, journal, $"Day {i}", "Along the shore."));
        }

        await stage.IndexAsync();
        stage.Models.All.Add(Models.Embedding("new-model", 1));

        // The model stops half-way through.
        var batches = 0;
        stage.Model.BeforeAnswer = () =>
        {
            stage.Model.Down = ++batches >= 1;
            return Task.CompletedTask;
        };
        (await stage.IndexAsync()).Should().BeFalse();
        stage.Model.BeforeAnswer = null;
        stage.Model.Down = false;
        (await stage.DbAsync(db => db.Vectors.CountAsync(v => v.Model == "Ollama/new-model", Ct))).Should().BeGreaterThan(0);
        stage.Model.Seen.Clear();
        (await SearchAsync(asha, "beach")).Ids.Should().BeEquivalentTo(entries, "the old vectors still answer");
        stage.Model.Seen.Should().ContainSingle().Which.Model.Should().Be("old-model");

        // The pause after a failure is the gateway's own; a new host starts without it.
        await using var next = Start();
        next.Models.All.Add(Models.Embedding("new-model", 1));
        (await next.IndexAsync()).Should().BeTrue();
        (await next.DbAsync(db => db.Vectors.AnyAsync(v => v.Model == "Ollama/old-model", Ct))).Should().BeFalse();
        next.Model.Seen.Clear();
        await using (var scope = next.Host.Services.CreateAsyncScope())
        {
            var hits = await scope.ServiceProvider.GetRequiredService<ISearchIndex>().SearchAsync(new("beach", ["journal"], asha.Id, 30), Ct);
            hits.Hits.Select(h => h.Id).Should().BeEquivalentTo(entries);
        }

        next.Model.Seen.Should().ContainSingle().Which.Model.Should().Be("new-model");

        // Back to the first model, for the tests that follow.
        await using var last = Start();
        (await last.IndexAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task Places_are_suggested_by_description_to_anyone()
    {
        await using var stage = Start();
        await stage.ReconcileAsync();
        (await stage.IndexAsync()).Should().BeTrue();
        using var guest = stage.Host.CreateClient();

        var json = JsonDocument.Parse(await guest.GetStringAsync("/api/v1/destinations/suggestions?q=pink-walled+capital+with+bazaars", Ct)).RootElement;

        json.GetProperty("byMeaning").GetBoolean().Should().BeTrue();
        var items = json.GetProperty("items").EnumerateArray().ToList();
        items.Should().HaveCountLessThanOrEqualTo(6);
        items[0].GetProperty("slug").GetString().Should().Be("jaipur");
        (await guest.GetAsync("/api/v1/destinations/suggestions", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await stage.DbAsync(db => db.Documents.CountAsync(d => d.Source == "place" && d.OwnerId == null, Ct)))
            .Should().Be(JsonDocument.Parse(await guest.GetStringAsync("/api/v1/destinations/filters", Ct)).RootElement.GetProperty("total").GetInt32());
    }

    // ---------- The golden set ----------

    private sealed class GoldenSource(Guid owner) : ISearchSource
    {
        private readonly List<SearchDocument> documents = [.. GoldenMemories.Entries.Select(e => new SearchDocument(Guid.CreateVersion7(), owner, "1", e.Title, e.Context, e.Text)).OrderBy(d => d.Id)];

        public string Name => "golden";

        public Guid IdOf(string key) => documents.Single(d => d.Title == GoldenMemories.Entries.Single(e => e.Key == key).Title).Id;

        public string KeyOf(Guid id) => GoldenMemories.Entries.Single(e => e.Title == documents.Single(d => d.Id == id).Title).Key;

        public IEnumerable<Guid> Ids => documents.Select(d => d.Id);

        public Task<IReadOnlyList<SearchStamp>> StampsAsync(Guid? after, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SearchStamp>>([.. documents.Where(d => after is null || d.Id.CompareTo(after.Value) > 0).Take(take).Select(d => new SearchStamp(d.Id, d.Stamp))]);

        public Task<IReadOnlyList<SearchDocument>> LoadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SearchDocument>>([.. documents.Where(d => ids.Contains(d.Id))]);
    }

    private async Task<(double Recall, double Mrr)> MeasureAsync(Stage stage, GoldenSource source, Guid owner)
    {
        double recall = 0, mrr = 0;
        foreach (var question in GoldenMemories.Questions)
        {
            var hits = (await stage.FindAsync(new(question.Text, ["golden"], owner, 5))).Hits.Select(h => source.KeyOf(h.Id)).ToList();
            recall += question.Expected.Count(hits.Contains) / (double)question.Expected.Length;
            var first = hits.FindIndex(question.Expected.Contains);
            mrr += first < 0 ? 0 : 1.0 / (first + 1);
            if (first != 0)
            {
                output.WriteLine($"{question.Text}: wanted {string.Join(", ", question.Expected)}; got {string.Join(", ", hits)}");
            }
        }

        (recall, mrr) = (recall / GoldenMemories.Questions.Count, mrr / GoldenMemories.Questions.Count);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"recall@5 {recall:F3}, MRR {mrr:F3}"));
        return (recall, mrr);
    }

    [Fact]
    public async Task Golden_set_by_words_alone()
    {
        var owner = Guid.NewGuid();
        var source = new GoldenSource(owner);
        await using var stage = Start(s => s.AddSingleton<ISearchSource>(source));
        stage.Model.Down = true;
        stage.Host.Services.GetRequiredService<ChangeQueue>().Add("golden", source.Ids);
        await stage.IndexAsync();

        var (recall, mrr) = await MeasureAsync(stage, source, owner);

        recall.Should().BeGreaterThanOrEqualTo(0.5);
        mrr.Should().BeGreaterThanOrEqualTo(0.5);
    }

    /// <summary>With the shipped model. ATLAS_OLLAMA_URL names a server that has it; the Ollama workflow in CI sets it.</summary>
    [Fact]
    public async Task Golden_set_with_the_real_model()
    {
        var server = Environment.GetEnvironmentVariable("ATLAS_OLLAMA_URL");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(server), "Set ATLAS_OLLAMA_URL to a server with nomic-embed-text:v1.5 to run this.");
        var owner = Guid.NewGuid();
        var source = new GoldenSource(owner);
        await using var host = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Ai:Providers:Ollama:Enabled", "true");
            b.UseSetting("Ai:Providers:Ollama:Endpoint", server);
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<ISearchSource>(source);
                s.RemoveAll<IModelRegistry>();
                s.AddSingleton<IModelRegistry>(new StaticModelRegistry([Models.Embedding("nomic-embed-text:v1.5", 10)]));
            });
        });
        await using var stage = new Stage(host, new FakeModel(), new Models());
        host.Services.GetRequiredService<ChangeQueue>().Add("golden", source.Ids);
        await stage.ReconcileAsync();
        (await stage.IndexAsync()).Should().BeTrue();

        // How far apart related and unrelated things are: MaxDistance has to lie between them.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var space = scope.ServiceProvider.GetRequiredService<EmbeddingSpace>();
            async Task<List<(string Key, double Distance)>> DistancesAsync(string text)
            {
                var vector = (await space.EmbedAsync([text], EmbedPurpose.Query, "Ollama/nomic-embed-text:v1.5", Ct)).Value![0].ToArray();
                return await stage.DbAsync(async db => (await db.Database.SqlQuery<Near>(
                    $"SELECT d.item_id AS id, v.embedding <=> {vector}::real[]::vector AS distance FROM ai.documents d JOIN ai.chunks c ON c.document_id = d.id JOIN ai.chunk_vectors v ON v.chunk_id = c.id WHERE d.owner_id = {owner} ORDER BY 2").ToListAsync(Ct))
                    .Select(n => (source.KeyOf(n.Id), n.Distance)).ToList());
            }

            foreach (var q in GoldenMemories.Questions)
            {
                var near = await DistancesAsync(q.Text);
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"wanted {near.Where(n => q.Expected.Contains(n.Key)).Max(n => n.Distance):F3}, best other {near.First(n => !q.Expected.Contains(n.Key)).Distance:F3}: {q.Text}"));
            }

            foreach (var text in GoldenMemories.Unrelated)
            {
                var nearest = (await DistancesAsync(text))[0].Distance;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"unrelated {nearest:F3}: {text}"));
            }
        }

        var (recall, mrr) = await MeasureAsync(stage, source, owner);
        foreach (var text in GoldenMemories.Unrelated)
        {
            output.WriteLine($"{text}: {(await stage.FindAsync(new(text, ["golden"], owner, 5))).Hits.Count} found");
        }

        foreach (var text in new[] { "somewhere quiet by the sea", "old temples and good food", "snowy mountains for hiking", "wildlife and national parks", "cheap place with beaches in December" })
        {
            var places = await stage.FindAsync(new(text, ["place"], null, 6, Loose: true));
            var names = await stage.DbAsync(db => db.Chunks.Where(c => c.Ordinal == 0 && db.Documents.Any(d => d.Id == c.DocumentId && d.Source == "place")).Join(db.Documents, c => c.DocumentId, d => d.Id, (c, d) => new { d.ItemId, c.Heading }).ToDictionaryAsync(x => x.ItemId, x => x.Heading.Split('\n')[0], Ct));
            output.WriteLine($"{text}: {string.Join(", ", places.Hits.Select(h => names[h.Id]))}");
        }

        recall.Should().BeGreaterThanOrEqualTo(0.9);
        mrr.Should().BeGreaterThanOrEqualTo(0.85);
    }

    private sealed record Near(Guid Id, double Distance);
}
