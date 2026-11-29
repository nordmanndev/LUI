using System.Text.Json;
using System.Text.Json.Serialization;
using Nordmann.LUI.Sample.Api;
using Nordmann.LUI.Sample.Data;
using Nordmann.LUI.Sample.Indexes;

namespace Nordmann.LUI.Sample;

/// <summary>
/// The composition of the sample: LUI through its hosting package, the indexes of the application (<see cref="SearchIndexes"/>) that
/// show the ways an application uses it, the routes in front of them, and the static client. <c>Program</c> runs it; the
/// integration tests start it on a port of their own.
/// <para>
/// The host pattern of the documentation (ADR-0076): the factory of <c>AddLui</c> only opens the catalog; after <c>Build()</c> the
/// application runs its own schema migration and creates its indexes (<c>catalog.Create</c>), so that a configuration error stops
/// the start at a line of this file; and the application's own service (<see cref="SearchInitializer"/>) calls
/// <c>catalog.Initialize()</c> in the background — the host is up at once, and <c>/api/ready</c> says "not ready" until it is done.
/// </para>
/// </summary>
public static class SampleApp
{
    /// <summary>The configuration key of the path of the SQLite file (ADR-0066).</summary>
    public const string PathKey = "Sample:Path";

    /// <summary>The configuration key of the German word list — where the sample looks for it before it downloads it.</summary>
    public const string WordListKey = "Sample:WordList";

    /// <summary>Builds the application: it opens the catalog, creates the indexes and fills the empty embedded ones; the background start (<c>Initialize()</c>) runs when the host starts.</summary>
    /// <param name="args">The command line; <c>--Sample:Path=…</c> and <c>--urls=…</c> are the ones that matter.</param>
    /// <returns>The application, not started.</returns>
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var path = builder.Configuration[PathKey] ?? "lui-sample.db";

        // In code and not in an appsettings.json: a project that references the sample (the integration tests) would copy the
        // file into its output, and every host started there would read a log level that is not its own.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        AddServices(builder.Services, path, builder.Configuration[WordListKey]);

        var app = builder.Build();

        // After Build(): the catalog is opened — only opened (ADR-0066) — and the application takes its steps in the open, so that an
        // error stops the start here and not inside the resolution of a service.
        var catalog = app.Services.GetRequiredService<LuiCatalog>();

        // 1. The application's own schema: the table exists before LUI is asked to link an index to it (ADR-0015, ADR-0017).
        SampleDatabase.Initialize(path);

        // 2. The indexes — fast, all or none, safe on every start. A definition that does not match the file, a table that is
        //    missing, a payload type that the registry does not know: each is an exception here, naming the definition.
        catalog.Create(SearchIndexes.Recipes, SearchIndexes.Names, SearchIndexes.Tags, SearchIndexes.Sessions);

        // 3. The seed of the embedded indexes — the application's own data, loaded once. What LUI needs at the start of a process
        //    (the triggers and the first sync of the linked index, the typo dictionaries) is the call of SearchInitializer.
        SampleSeed.Apply(app.Services.GetRequiredService<SampleIndexes>());
        UseClient(app);

        SuggestEndpoint.Map(app);
        IndexEndpoints.Map(app);
        CatalogEndpoints.Map(app);
        SessionEndpoints.Map(app);
        app.MapGet("/api/health", (RequestStats stats) => Results.Ok(new { status = "ok", suggest = new { served = stats.Served, aborted = stats.Aborted } }));
        app.MapFallbackToFile("index.html");
        return app;
    }

    /// <summary>
    /// The settings of the catalog of the application. The tests of the application open a catalog with the same settings: the
    /// registry of the payload types is part of what the application's search is.
    /// </summary>
    internal static LuiCatalogOptions CatalogOptions() => new()
    {
        // The catalog is configured the way the measurements of ADR-0020 measure it: a page cache of 512 MB. A stock of a
        // million entries is a bulk load — the settings are what make it a bulk load and not a million small writes.
        Pragmas = new LuiPragmas { CacheSizeMegabytes = 512 },

        // the serializers of the payload types of the embedded indexes: one registry (ADR-0072)
        Payloads = new LuiPayloadRegistry().Use(SampleJsonContext.Default),
    };

    private static void AddServices(IServiceCollection services, string path, string? wordList)
    {
        services
            // The container holds the catalog and nothing else (ADR-0033): the indexes of the sample are its own.
            // The factory only opens the catalog (ADR-0066, ADR-0076): creating the indexes and initializing them are steps
            // after Build().
            .AddLui(_ => LuiCatalog.OpenOrCreate(path, CatalogOptions()));

        services.AddSingleton<RequestStats>();
        services.AddSingleton<FillJobs>();
        services.AddSingleton(provider => new SampleIndexes(Facades(provider.GetRequiredService<LuiCatalog>(), path, wordList)));

        // The outbox of the linked index: the triggers of the application note a changed row, and this loop of the host
        // applies the notes every two seconds (ADR-0015, ADR-0076). It does nothing at the start — that is Initialize().
        services.AddLuiOutbox(TimeSpan.FromSeconds(2));

        // The application's own background start: the host comes up at once; the search is complete when Initialize() says Ready.
        services.AddHostedService<SearchInitializer>();
    }

    /// <summary>The indexes behind the page, each with the description the index panel shows. A facade asks the catalog for its handle where it uses it.</summary>
    private static List<ISampleIndex> Facades(LuiCatalog catalog, string path, string? wordList) =>
    [
        new EmbeddedPayloadSampleIndex(
            catalog,
            SearchIndexes.Recipes,
            SampleSeed.Recipes,
            payloadDescription: "JSON {category, minutes, emoji}, stored by LUI",
            description: "Cookbook. Several words, so 'kuchen' finds 'Gedeckter Apfelkuchen' by its second word."),
        new EmbeddedSampleIndex(
            catalog,
            SearchIndexes.Names,
            SampleSeed.Names,
            description: "People. Typo tolerance with a dictionary of its own: 'megn' becomes 'megan' here, and in 'tags' it finds nothing."),
        new LinkedSampleIndex(
            catalog,
            SearchIndexes.Tags,
            path,
            payloadDescription: "columns kind, color — read from the table",
            description: "Tags in the application's own table. 'vegan' has the priority System and comes first for every input it matches."),
        // The bulk indexes (ADR-0029): they hold what a source produces for the number the user asks for. They are not
        // created at the start — an index of a million entries is minutes of work, and nobody pays for it who does not want
        // it. The index of LUI is created when the panel asks for it, and loaded when the button of the panel is pressed.
        new BulkSampleIndex(catalog, new WordSource(wordList)),
        new BulkSampleIndex(catalog, new PeopleSource()),
        new BulkSampleIndex(catalog, new HashtagSource()),
    ];

    /// <summary>The static client, behind a strict policy: no inline script, no inline style, so the escaping in the client is not the only thing between a hostile entry and the DOM.</summary>
    private static void UseClient(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            context.Response.Headers.ContentSecurityPolicy =
                "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            await next(context).ConfigureAwait(false);
        });

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            // a sample that is edited and reloaded: no stale module
            OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
        });
    }
}
