using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json;
using AwesomeAssertions;
using MemoryPack;
using RajFinancial.Shared;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Assets.Metadata;
using RajFinancial.Shared.Contracts.Auth;
using RajFinancial.Shared.Contracts.Entities;
using RajFinancial.Shared.Entities;
using RajFinancial.Shared.Entities.Assets;

namespace RajFinancial.Api.Tests.Serialization;

public sealed class MemoryPackViewerTripwireTests
{
    [Fact]
    public void SerializedRoutes_MatchRouteMapAndAllowlist()
    {
        var repoRoot = FindRepositoryRoot();
        var callSitePairs = ScanSerializedCallSites(repoRoot);
        var routePath = Path.Join(repoRoot, "tools", "insomnia", "memorypack-viewer", "routes.json");
        var allowlistPath = Path.Join(repoRoot, "tools", "insomnia", "memorypack-viewer", "allowlist.json");

        using var routeDocument = JsonDocument.Parse(File.ReadAllText(routePath));
        using var allowlistDocument = JsonDocument.Parse(File.ReadAllText(allowlistPath));

        var mappedRouteEntries = routeDocument.RootElement.GetProperty("routes")
            .EnumerateArray()
            .Select(RoutePair.FromJson)
            .ToArray();

        var allowlistedRouteEntries = allowlistDocument.RootElement.GetProperty("allowlist")
            .EnumerateArray()
            .Select(RoutePair.FromJson)
            .ToArray();

        var callSiteSet = callSitePairs.ToHashSet();
        var mappedPairs = mappedRouteEntries.ToHashSet();
        var allowlistedPairs = allowlistedRouteEntries.ToHashSet();
        var missing = callSiteSet.Except(mappedPairs.Union(allowlistedPairs)).ToArray();
        var extra = mappedPairs.Union(allowlistedPairs).Except(callSiteSet).ToArray();
        var mappedDuplicates = FindDuplicates(mappedRouteEntries);
        var allowlistDuplicates = FindDuplicates(allowlistedRouteEntries);
        var overlaps = mappedPairs.Intersect(allowlistedPairs).ToArray();
        var staleAllowlist = allowlistedPairs.Except(callSiteSet).ToArray();

        var diagnostics = new List<string>();
        if (missing.Length > 0)
            diagnostics.Add($"Missing routes: {FormatRoutes(missing)}");
        if (extra.Length > 0)
            diagnostics.Add($"Extra routes: {FormatRoutes(extra)}");
        if (mappedDuplicates.Length > 0)
            diagnostics.Add($"Duplicate routes in routes.json: {FormatRoutes(mappedDuplicates)}");
        if (allowlistDuplicates.Length > 0)
            diagnostics.Add($"Duplicate routes in allowlist.json: {FormatRoutes(allowlistDuplicates)}");
        if (overlaps.Length > 0)
            diagnostics.Add($"Routes present in both files: {FormatRoutes(overlaps)}");
        if (staleAllowlist.Length > 0)
            diagnostics.Add($"Stale allowlist entries without a serialized call site: {FormatRoutes(staleAllowlist)}");

        diagnostics.Should().BeEmpty(
            "serialized route pairs must match exactly once across routes.json and allowlist.json; "
            + "add supported routes to tools/insomnia/memorypack-viewer/routes.json "
            + "or keep unsupported routes in allowlist.json with a reason");

        var hostPath = Path.Join(repoRoot, "src", "Api", "host.json");
        using var hostDocument = JsonDocument.Parse(File.ReadAllText(hostPath));
        var hostRoutePrefix = GetPropertyOrDefault(
            GetPropertyOrDefault(
                GetPropertyOrDefault(hostDocument.RootElement, "extensions"),
                "http"),
            "routePrefix");
        var hostPrefix = hostRoutePrefix.ValueKind == JsonValueKind.String
            ? hostRoutePrefix.GetString()!
            : "api";
        var mappedPrefix = routeDocument.RootElement.TryGetProperty("routePrefix", out var routePrefixElement)
            ? routePrefixElement.GetString()
            : "api";

        mappedPrefix.Should().Be(hostPrefix,
            "routePrefix must match src/Api/host.json (Azure Functions defaults to api when omitted)");
    }

    private static HashSet<RoutePair> ScanSerializedCallSites(string repoRoot)
    {
        var apiRoot = Path.Join(repoRoot, "src", "Api");
        var paths = Directory.EnumerateFiles(apiRoot, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(repoRoot, file));
        return SerializedRouteScanner.FindSerializedRoutesInFiles(paths,
                path => File.ReadAllText(Path.Join(repoRoot, path)))
            .Select(pair => new RoutePair(pair.Method, pair.Route))
            .ToHashSet();
    }

    private static RoutePair[] FindDuplicates(IEnumerable<RoutePair> pairs) =>
        pairs.GroupBy(pair => pair)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();

    private static string FormatRoutes(IEnumerable<RoutePair> pairs) =>
        string.Join(", ", pairs.Select(pair => pair.ToString()));

    private static JsonElement GetPropertyOrDefault(JsonElement parent, string propertyName) =>
        parent.ValueKind == JsonValueKind.Object &&
        parent.TryGetProperty(propertyName, out var value)
            ? value
            : default;

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if ((Directory.Exists(Path.Join(directory.FullName, ".git")) ||
                 File.Exists(Path.Join(directory.FullName, ".git"))) &&
                File.Exists(Path.Join(directory.FullName, "src", "RajFinancial.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find the repository root containing src/RajFinancial.sln.");
    }

    private readonly record struct RoutePair(string Method, string Template)
    {
        public static RoutePair FromJson(JsonElement route) =>
            new(route.GetProperty("method").GetString()!.ToUpperInvariant(),
                route.GetProperty("template").GetString()!);

        public override string ToString() => $"{Method} {Template}";
    }
}

public sealed class SerializedRouteScannerTests
{
    [Fact]
    public void FindSerializedRoutes_leaves_out_route_constraints()
    {
        const string source = """
            public class Endpoints
            {
                public void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets/{id:regex(^(?!summary$).*$)}/{name}")] object request) =>
                    context.CreateSerializedResponseAsync(request);
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().ContainSingle().Which.Should().Be(("GET", "assets/{id}/{name}"));
    }

    [Fact]
    public void FindSerializedRoutes_handles_multiline_attribute_and_verbatim_route()
    {
        const string source = """
            public class Endpoints
            {
                public void Get(
                    [HttpTrigger(
                        AuthorizationLevel.Anonymous,
                        "get",
                        Route = @"assets/{id}")]
                    HttpRequestData request)
                {
                    context.CreateSerializedResponseAsync(request);
                }
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().ContainSingle().Which.Should().Be(("GET", "assets/{id}"));
    }

    [Fact]
    public void FindSerializedRoutes_emits_one_pair_for_each_trigger_verb()
    {
        const string source = """
            public class Endpoints
            {
                public void Handle(
                    [HttpTrigger(AuthorizationLevel.Anonymous, "get", "post", Route = "assets")]
                    HttpRequestData request)
                {
                    context.CreateSerializedResponseAsync(request);
                }
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().BeEquivalentTo([("GET", "assets"), ("POST", "assets")]);
    }

    [Fact]
    public void FindSerializedRoutes_does_not_assign_a_later_helper_to_previous_endpoint()
    {
        const string source = """
            public class Endpoints
            {
                public void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets")] HttpRequestData request)
                {
                    context.CreateSerializedResponseAsync(request);
                }

                private void Helper()
                {
                    context.CreateSerializedResponseAsync(request);
                }
            }
            """;

        var act = () => SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*method 'Helper'*without an HttpTrigger*");
    }

    [Fact]
    public void FindSerializedRoutes_ignores_call_inside_comment()
    {
        const string source = """
            public class Endpoints
            {
                // context.CreateSerializedResponseAsync(request);
                /* context.CreateSerializedResponseAsync(request); */
                private string text = "context.CreateSerializedResponseAsync(request)";
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().BeEmpty();
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("@\"\"")]
    [InlineData("$\"\"")]
    public void FindSerializedRoutes_finds_calls_after_empty_strings(string literal)
    {
        var source = $$"""
            class Endpoints
            {
                void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets")] object request)
                {
                    var value = {{literal}};
                    context.CreateSerializedResponseAsync(request);
                }
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().ContainSingle().Which.Should().Be(("GET", "assets"));
    }

    [Theory]
    [InlineData("CreateSerializedResponseAsync<Foo>(request)")]
    [InlineData("context.CreateSerializedResponseAsync<Foo>(request)")]
    [InlineData("CreateSerializedResponseAsync(request)")]
    [InlineData("context?.CreateSerializedResponseAsync(request)")]
    public void FindSerializedRoutes_finds_invocation_forms(string invocation)
    {
        var source = $$"""
            class Endpoints
            {
                void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets")] object request)
                {
                    {{invocation}};
                }
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().ContainSingle().Which.Should().Be(("GET", "assets"));
    }

    [Fact]
    public void FindSerializedRoutes_ignores_preprocessor_text_and_raw_strings()
    {
        const string source = """"
            #region Don't
            class Endpoints
            {
                void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets")] object request)
                {
                    var text = """context.CreateSerializedResponseAsync(request)""";
                    context.CreateSerializedResponseAsync(request);
                }
            }
            #endregion
            """";

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().ContainSingle().Which.Should().Be(("GET", "assets"));
    }

    [Fact]
    public void FindSerializedRoutes_handles_expression_bodied_endpoint()
    {
        const string source = """
            class Endpoints
            {
                object Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets")] object request) =>
                    context.CreateSerializedResponseAsync(request);
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().ContainSingle().Which.Should().Be(("GET", "assets"));
    }

    [Fact]
    public void FindSerializedRoutes_attributes_local_functions_lambdas_and_catch_filters_to_endpoint()
    {
        const string source = """
            class Endpoints
            {
                void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "assets")] object request)
                {
                    void Local() => context.CreateSerializedResponseAsync(request);
                    Action action = () => context.CreateSerializedResponseAsync(request);
                    try { action(); }
                    catch (Exception) when (condition) { context.CreateSerializedResponseAsync(request); }
                }
            }
            """;

        var result = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        result.Should().HaveCount(3).And.OnlyContain(route => route.Method == "GET" && route.Route == "assets");
    }

    [Theory]
    [InlineData("\"assets/\" + suffix")]
    [InlineData("RouteConstant")]
    public void FindSerializedRoutes_rejects_nonliteral_route(string route)
    {
        var source = $$"""
            class Endpoints
            {
                void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = {{route}})] object request) =>
                    context.CreateSerializedResponseAsync(request);
            }
            """;

        var act = () => SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*snippet.cs*Route*string literal*");
    }

    [Fact]
    public void FindSerializedRoutes_rejects_syntax_errors()
    {
        const string source = "class Endpoints { void Broken( }";

        var act = () => SerializedRouteScanner.FindSerializedRoutes(source, "broken.cs");

        act.Should().Throw<InvalidOperationException>().WithMessage("*broken.cs*syntax*");
    }

    [Theory]
    [InlineData("#if DEBUG\nclass C { void M() => ctx.CreateSerializedResponseAsync(); }\n#endif")]
    [InlineData("#if !X\n#else\nclass C { void M() => ctx.CreateSerializedResponseAsync(); }\n#endif")]
    [InlineData("#if false\nclass C { void M() => ctx.CreateSerializedResponseAsync(); }\n#endif")]
    [InlineData("#if true\n#elif X\n#endif")]
    public void FindSerializedRoutes_rejects_conditional_compilation(string source)
    {
        var act = () => SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*snippet.cs:1*conditional compilation*");
    }

    [Theory]
    [InlineData("Run(ctx.CreateSerializedResponseAsync);")]
    [InlineData("var f = ctx.CreateSerializedResponseAsync<Foo>;")]
    [InlineData("Run(CreateSerializedResponseAsync);")]
    [InlineData("ctx.CreateSerializedResponseAsync.Target();")]
    public void FindSerializedRoutes_rejects_method_group_references(string statement)
    {
        var source = $$"""
            class C
            {
                void M() { {{statement}} }
            }
            """;

        var act = () => SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*snippet.cs:3*CreateSerializedResponseAsync*");
    }

    [Fact]
    public void FindSerializedRoutes_allows_nameof_declarations_regions_and_pragmas()
    {
        const string source = """
            #region Sample
            #pragma warning disable
            class C
            {
                void CreateSerializedResponseAsync() { }
                string Name() => nameof(C.CreateSerializedResponseAsync);
            }
            #pragma warning restore
            #endregion
            """;

        SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs").Should().BeEmpty();
    }

    [Theory]
    [InlineData("\"get\", Verbs.Post")]
    [InlineData("Verbs.Get, \"post\"")]
    [InlineData("\"get\", \"po\" + \"st\"")]
    public void FindSerializedRoutes_rejects_nonliteral_verbs_even_when_other_verbs_are_literals(string verbs)
    {
        var source = $$"""
            class C
            {
                void Get([HttpTrigger(AuthorizationLevel.Anonymous, {{verbs}}, Route = "assets")] object request)
                    => ctx.CreateSerializedResponseAsync(request);
            }
            """;

        var act = () => SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*snippet.cs:*HTTP verb*string literal*");
    }

    [Fact]
    public void FindSerializedRoutes_keeps_every_verb_of_a_methods_only_trigger()
    {
        const string source = """
            class C
            {
                void Save([HttpTrigger("patch", "post", Route = "assets")] object request)
                    => ctx.CreateSerializedResponseAsync(request);
            }
            """;

        var routes = SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        routes.Should().BeEquivalentTo(new[] { ("PATCH", "assets"), ("POST", "assets") });
    }

    [Theory]
    [InlineData("Verbs.Patch, \"post\"")]
    [InlineData("Auth.Anonymous, \"get\"")]
    public void FindSerializedRoutes_rejects_a_leading_argument_that_is_neither_a_verb_nor_an_authorization_level(string arguments)
    {
        var source = $$"""
            class C
            {
                void Save([HttpTrigger({{arguments}}, Route = "assets")] object request)
                    => ctx.CreateSerializedResponseAsync(request);
            }
            """;

        var act = () => SerializedRouteScanner.FindSerializedRoutes(source, "snippet.cs");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*snippet.cs:*first HttpTrigger argument*AuthorizationLevel*");
    }

    [Fact]
    public void FindSerializedRoutesInFiles_scans_outside_functions_and_skips_build_directories()
    {
        var files = new Dictionary<string, string>
        {
            ["Endpoints/Other.cs"] = """
                class C
                {
                    void Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "outside")] object req)
                        => ctx.CreateSerializedResponseAsync(req);
                }
                """,
            ["bin/Debug/Generated.cs"] = "invalid",
            [@"nested\obj\Generated.cs"] = "invalid",
            ["binary/Source.cs"] = "class C { }"
        };
        var read = new List<string>();

        var result = SerializedRouteScanner.FindSerializedRoutesInFiles(files.Keys, path =>
        {
            read.Add(path);
            return files[path];
        });

        result.Should().ContainSingle().Which.Should().Be(("GET", "outside"));
        read.Should().BeEquivalentTo("Endpoints/Other.cs", "binary/Source.cs");
    }

    [Fact]
    public void FindSerializedRoutesInFiles_rejects_helpers_outside_functions()
    {
        const string source = "class C { void Helper() => ctx.CreateSerializedResponseAsync(); }";

        var act = () => SerializedRouteScanner.FindSerializedRoutesInFiles(
            ["Services/Helper.cs"], _ => source);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Services/Helper.cs:1*method 'Helper'*without an HttpTrigger*");
    }
}

public sealed class MemoryPackViewerFixtureTests
{
    private const string REGENERATE_FIXTURES = "REGENERATE_MEMORYPACK_FIXTURES";

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public void ToJsonValue_formats_dates_invariantly(string cultureName)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            var date = new DateTime(2026, 5, 4, 10, 30, 0, DateTimeKind.Utc);
            var offsetDate = new DateTimeOffset(2026, 5, 4, 12, 30, 0, TimeSpan.FromHours(2));

            ToJsonValue(date).Should().Be("2026-05-04T10:30:00.000Z");
            ToJsonValue(offsetDate).Should().Be("2026-05-04T10:30:00.000Z");
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("../fixture")]
    [InlineData("..\\fixture")]
    [InlineData("fixture/part")]
    [InlineData("fixture\\part")]
    [InlineData("fixture..json")]
    [InlineData("/absolute")]
    public void ValidateFixtureFileName_rejects_unsafe_paths(string fileName)
    {
        var act = () => ValidateFixtureFileName(fileName);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SerializedRouteDtos_MatchCheckedInFixtures()
    {
        var repoRoot = FindRepositoryRoot();
        var fixtureDirectory = Path.Join(repoRoot, "tools", "insomnia", "memorypack-viewer", "fixtures");
        var routesPath = Path.Join(repoRoot, "tools", "insomnia", "memorypack-viewer", "routes.json");
        var shouldRegenerate = string.Equals(
            Environment.GetEnvironmentVariable(REGENERATE_FIXTURES),
            "1",
            StringComparison.Ordinal);

        Directory.CreateDirectory(fixtureDirectory);

        var cases = BuildFixtureCases();
        var manifest = cases.Select(fixture => new FixtureManifest(
            fixture.Name,
            fixture.Method,
            fixture.Url,
            fixture.Type,
            fixture.Shape)).ToArray();
        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };
        var serializedManifest = JsonSerializer.Serialize(manifest, jsonOptions);
        var manifestPath = Path.Join(fixtureDirectory, "manifest.json");

        if (shouldRegenerate)
            WriteAllTextFixture(fixtureDirectory, "manifest.json", serializedManifest);
        else
        {
            File.Exists(manifestPath).Should().BeTrue("the checked-in fixture manifest is required");
            JsonNode.DeepEquals(
                    JsonNode.Parse(File.ReadAllText(manifestPath)),
                    JsonNode.Parse(serializedManifest))
                .Should().BeTrue("the checked-in fixture manifest must match the generated fixture cases");
        }

        using var routesDocument = JsonDocument.Parse(File.ReadAllText(routesPath));
        var routePrefix = routesDocument.RootElement.TryGetProperty("routePrefix", out var prefixElement)
            ? prefixElement.GetString() ?? "api"
            : "api";
        var routes = routesDocument.RootElement.GetProperty("routes")
            .EnumerateArray()
            .Select(route => new RouteDefinition(
                route.GetProperty("method").GetString()!.ToUpperInvariant(),
                route.GetProperty("template").GetString()!,
                route.GetProperty("type").GetString()!,
                route.GetProperty("shape").GetString()!))
            .ToArray();

        foreach (var route in routes)
        {
            cases.Any(fixture =>
                    string.Equals(route.Method, fixture.Method, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(route.Type, fixture.Type, StringComparison.Ordinal) &&
                    string.Equals(route.Shape, fixture.Shape, StringComparison.Ordinal) &&
                    RouteMatches(route.Template, fixture.Url, routePrefix))
                .Should().BeTrue(
                    $"because {route.Method} {route.Template} ({route.Type}, {route.Shape}) needs a fixture");
        }

        foreach (var fixture in cases)
        {
            ValidateFixtureFileName(fixture.Name);
            var bytes = fixture.Serialize();
            var binPath = Path.Join(fixtureDirectory, $"{fixture.Name}.bin");
            var expectedJson = JsonSerializer.Serialize(
                ToJsonValue(fixture.Value),
                new JsonSerializerOptions { WriteIndented = true });
            var expectedPath = Path.Join(fixtureDirectory, $"{fixture.Name}.expected.json");

            if (shouldRegenerate)
            {
                File.WriteAllBytes(binPath, bytes);
                WriteAllTextFixture(fixtureDirectory, $"{fixture.Name}.expected.json", expectedJson);
                continue;
            }

            File.Exists(binPath).Should().BeTrue(
                $"because {fixture.Name}.bin is required; regenerate with {REGENERATE_FIXTURES}=1");
            File.ReadAllBytes(binPath).Should().Equal(bytes,
                $"because {fixture.Name}.bin drifted; regenerate with {REGENERATE_FIXTURES}=1");
            File.Exists(expectedPath).Should().BeTrue(
                $"because {fixture.Name}.expected.json is required");
            JsonNode.DeepEquals(
                    JsonNode.Parse(File.ReadAllText(expectedPath)),
                    JsonNode.Parse(expectedJson))
                .Should().BeTrue($"because {fixture.Name}.expected.json drifted; regenerate with {REGENERATE_FIXTURES}=1");
        }
    }

    private static FixtureCase[] BuildFixtureCases()
    {
        var syntheticId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var entityId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var contactId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var fixedTime = new DateTime(2026, 5, 4, 10, 30, 0, DateTimeKind.Utc);
        var vehicle = new VehicleMetadata
        {
            Make = "Synthetic",
            Model = "Fixture",
            Year = 2026,
            Mileage = 1200,
            Color = "Blue",
            LicensePlate = "SYN-001"
        };

        var asset = new AssetDto
        {
            Id = syntheticId,
            Name = "Synthetic vehicle",
            Type = AssetType.Vehicle,
            CurrentValue = 12345.67,
            PurchasePrice = null,
            PurchaseDate = fixedTime,
            Description = null,
            Location = "Synthetic City",
            Sensitive = new AssetSensitiveDto
            {
                AccountNumber = new SensitiveValueDto { HasValue = true, Masked = "••••1234" },
                Vin = new SensitiveValueDto { HasValue = true, Masked = "•••••••••••123456" }
            },
            InstitutionName = "Synthetic Bank",
            IsDepreciable = true,
            IsDisposed = false,
            HasBeneficiaries = false,
            Version = "00000000000007d1",
            CreatedAt = fixedTime,
            UpdatedAt = null,
            Metadata = vehicle
        };

        var assetDetail = new AssetDetailDto
        {
            Id = syntheticId,
            Name = "Synthetic vehicle",
            Type = AssetType.Vehicle,
            CurrentValue = 12345.67,
            PurchasePrice = 15000,
            PurchaseDate = fixedTime,
            Description = null,
            Location = "Synthetic City",
            Sensitive = new AssetSensitiveDto
            {
                AccountNumber = new SensitiveValueDto { HasValue = true, Masked = "••••1234" },
                Vin = new SensitiveValueDto { HasValue = true, Masked = "•••••••••••123456" }
            },
            InstitutionName = "Synthetic Bank",
            IsDepreciable = true,
            DepreciationMethod = DepreciationMethod.StraightLine,
            SalvageValue = 2000,
            UsefulLifeMonths = 60,
            InServiceDate = fixedTime,
            AccumulatedDepreciation = 100,
            BookValue = 14900,
            MonthlyDepreciation = 215,
            DepreciationPercentComplete = 0.25,
            IsDisposed = false,
            DisposalDate = null,
            DisposalPrice = null,
            DisposalNotes = null,
            MarketValue = 12345.67,
            LastValuationDate = fixedTime,
            HasBeneficiaries = true,
            Version = "00000000000007d1",
            Beneficiaries =
            [
                new BeneficiaryAssignmentDto
                {
                    BeneficiaryId = Guid.Parse("55555555-5555-5555-5555-555555555555"),
                    BeneficiaryName = "Synthetic Beneficiary",
                    Relationship = "Child",
                    AllocationPercent = 100,
                    Type = "Primary"
                }
            ],
            CreatedAt = fixedTime,
            UpdatedAt = null,
            Metadata = vehicle
        };

        var role = new EntityRoleDto
        {
            Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
            EntityId = entityId,
            ContactId = contactId,
            RoleType = EntityRoleType.Trustee,
            Title = null,
            OwnershipPercent = 25.5,
            BeneficialInterestPercent = null,
            IsSignatory = true,
            IsPrimary = true,
            SortOrder = 1,
            EffectiveDate = fixedTime,
            EndDate = null,
            Notes = null
        };

        var profile = new UserProfileResponse
        {
            UserId = "11111111-1111-1111-1111-111111111111",
            DisplayName = "Synthetic User",
            Locale = "en-US",
            Timezone = "America/Chicago",
            Currency = "USD",
            CreatedAt = fixedTime
        };

        var unionCases = new IAssetMetadata[]
        {
            vehicle,
            new RealEstateMetadata
            {
                Address = "100 Sample Street",
                Address2 = "Unit 2",
                City = "Example City",
                State = "EX",
                ZipCode = "00000",
                Country = "US",
                PropertyType = PropertyType.Condo,
                SquareFeet = 1200,
                YearBuilt = 2020,
                LotSizeAcres = 0.1,
                Bedrooms = 2,
                Bathrooms = 1.5
            },
            new InvestmentMetadata
            {
                AccountType = InvestmentAccountType.Joint,
                Holdings =
                [
                    new Holding
                    {
                        Ticker = "SYN",
                        Name = "Synthetic Fund",
                        HoldingType = HoldingType.Etf,
                        Shares = 12.5,
                        CostBasis = 500,
                        CurrentPrice = 45
                    }
                ],
                GrantDate = fixedTime,
                TotalSharesGranted = 100,
                SharesVested = 25,
                VestingSchedule = [new VestingEvent { Date = fixedTime.AddMonths(1), Shares = 25 }],
                Ticker = "SYN",
                GrantPricePerShare = 40
            },
            new RetirementMetadata
            {
                AccountType = RetirementAccountType.Ira,
                EmployerMatchTiers = [new EmployerMatchTier { MatchPercent = 50, OnFirst = 6 }],
                VestingPercent = 75,
                VestingScheduleMonths = 48,
                ProjectedAnnualContribution = 6000,
                Salary = 80000
            },
            new BankAccountMetadata
            {
                BankAccountType = BankAccountType.Savings,
                Apy = 3.5,
                MaturityDate = fixedTime.AddYears(1),
                Term = 12,
                IsJointAccount = true
            },
            new InsuranceMetadata
            {
                PolicyType = InsurancePolicyType.UniversalLife,
                CashValue = 4000,
                DeathBenefit = 100000,
                PremiumAmount = 100,
                PremiumFrequency = PremiumFrequency.Quarterly,
                PolicyStartDate = fixedTime,
                PolicyEndDate = fixedTime.AddYears(20),
                Riders =
                [
                    new PolicyRider
                    {
                        RiderType = PolicyRiderType.WaiverOfPremium,
                        Name = "Synthetic rider",
                        Value = 10000,
                        AnnualCost = 25
                    }
                ],
                DividendOption = DividendOption.CashPayment,
                AnnualDividend = 100
            },
            new BusinessMetadata
            {
                EntityType = BusinessEntityType.Llc,
                OwnershipPercent = 25,
                NaicsCode = "000000",
                DunsNumber = "000000000",
                Industry = "Synthetic industry",
                AnnualRevenue = 15000,
                NumberOfEmployees = 3,
                FoundedDate = fixedTime,
                Registrations =
                [
                    new StateRegistration
                    {
                        State = "EX",
                        SosNumber = "SOS-001",
                        FilingDate = fixedTime,
                        IsFormationState = true
                    }
                ]
            },
            new PersonalPropertyMetadata
            {
                Category = PersonalPropertyCategory.Furniture,
                CustomCategory = "Synthetic furniture",
                Condition = ItemCondition.Excellent,
                SerialNumber = "SER-001",
                Brand = "Synthetic Brand",
                ModelNumber = "MODEL-1",
                AppraiserName = "Synthetic Appraiser",
                LastAppraisalDate = fixedTime,
                InsuredValue = 1500
            },
            new CollectibleMetadata
            {
                Category = CollectibleCategory.Stamps,
                CustomCategory = "Synthetic collection",
                Condition = ItemCondition.Good,
                Provenance = "Synthetic provenance",
                SerialNumber = "COL-001",
                CertificationBody = "Synthetic Certification",
                CertificationNumber = "CERT-001",
                Grade = "A",
                Edition = "Sample edition",
                Artist = "Synthetic Artist",
                AppraiserName = "Synthetic Appraiser",
                LastAppraisalDate = fixedTime,
                InsuredValue = 700
            },
            new CryptocurrencyMetadata
            {
                WalletType = CryptoWalletType.HardwareWallet,
                Holdings =
                [
                    new CryptoHolding
                    {
                        CoinSymbol = "SYN",
                        CoinName = "Synthetic Coin",
                        Quantity = 2.5,
                        CostBasis = 200,
                        CurrentPrice = 100,
                        IsStaking = true,
                        StakingApy = 2
                    }
                ]
            },
            new IntellectualPropertyMetadata
            {
                IpType = IpType.Trademark,
                RegistrationNumber = "TM-001",
                Jurisdiction = "EX",
                FilingDate = fixedTime,
                IssueDate = fixedTime.AddMonths(1),
                ExpirationDate = fixedTime.AddYears(10),
                Status = IpStatus.Active,
                Licensee = "Synthetic Licensee",
                RoyaltyRate = 3,
                AnnualRevenue = 500
            },
            new OtherAssetMetadata
            {
                Category = "Synthetic category",
                CustomFields =
                [
                    new CustomField { Key = "Synthetic key", Value = "Synthetic value" }
                ]
            }
        };

        var cases = new List<FixtureCase>
        {
            FixtureCase.ForSingle("get-assets-list", "GET", "/api/assets", new AssetPageDto { Items = [asset], NextCursor = "synthetic-cursor" }),
            FixtureCase.ForSingle("get-assets-empty", "GET", "/api/assets", new AssetPageDto { Items = [] }),
            FixtureCase.ForSingle("get-assets-summary", "GET", "/api/assets/summary", new PortfolioSummaryDto
            {
                TotalValue = 1000.55, TotalAssets = 3, DisposedAssets = 2,
                ByType = [new AssetTypeSummaryDto { Type = AssetType.Vehicle, Count = 3, TotalValue = 1000.55 }]
            }),
            FixtureCase.ForSingle("get-assets-id", "GET", "/api/assets/11111111-1111-1111-1111-111111111111", assetDetail),
            FixtureCase.ForSingle("post-assets", "POST", "/api/assets", asset),
            FixtureCase.ForSingle("put-assets-id", "PUT", "/api/assets/11111111-1111-1111-1111-111111111111", asset),
            FixtureCase.ForSingle("get-assets-id-depreciation", "GET", "/api/assets/11111111-1111-1111-1111-111111111111/depreciation", new DepreciationScheduleDto
            {
                AssetId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                Method = DepreciationMethod.StraightLine,
                CostBasis = 1200,
                SalvageValue = 0,
                UsefulLifeMonths = 12,
                InServiceDate = new DateTime(2025, 1, 15, 0, 0, 0, DateTimeKind.Utc),
                AccumulatedDepreciation = 1200,
                BookValue = 0,
                Years =
                [
                    new DepreciationYearDto
                    {
                        Year = 2025,
                        Months = 12,
                        OpeningBookValue = 1200,
                        Depreciation = 1200,
                        AccumulatedDepreciation = 1200,
                        ClosingBookValue = 0
                    }
                ]
            }),
            FixtureCase.ForSingle("post-assets-id-dispose", "POST", "/api/assets/11111111-1111-1111-1111-111111111111/dispose", assetDetail),
            FixtureCase.ForSingle("post-assets-id-restore", "POST", "/api/assets/11111111-1111-1111-1111-111111111111/restore", assetDetail with
            {
                IsDisposed = false, DisposalDate = null, DisposalPrice = null, DisposalNotes = null
            }),
            FixtureCase.ForArray("get-entity-roles-list", "GET", "/api/entities/22222222-2222-2222-2222-222222222222/roles", [role]),
            FixtureCase.ForArray("get-entity-roles-empty", "GET", "/api/entities/22222222-2222-2222-2222-222222222222/roles", Array.Empty<EntityRoleDto>()),
            FixtureCase.ForSingle("post-entity-role", "POST", "/api/entities/22222222-2222-2222-2222-222222222222/roles", role),
            FixtureCase.ForSingle("get-profile-me", "GET", "/api/profile/me", profile),
            FixtureCase.ForSingle("put-profile-me", "PUT", "/api/profile/me", profile)
        };

        foreach (var metadata in unionCases)
        {
            var unionAssetDetail = assetDetail with { Metadata = metadata };
            cases.Add(FixtureCase.ForSingle(
                $"asset-union-{metadata.GetType().Name}",
                "GET",
                "/api/assets/11111111-1111-1111-1111-111111111111",
                unionAssetDetail));
        }

        return cases.ToArray();
    }

    private static object? ToJsonValue(object? value)
    {
        if (value is null)
            return null;

        var type = value.GetType();
        if (value is string text)
            return text;
        if (value is Guid guid)
            return guid.ToString();
        if (value is Enum enumValue)
            return Convert.ToInt32(enumValue);
        if (value is DateTime dateTime)
            return dateTime.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        if (value is DateTimeOffset dateTimeOffset)
            return dateTimeOffset.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        if (value is bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal)
            return value;

        if (value is Array array)
            return Enumerable.Range(0, array.Length)
                .Select(index => ToJsonValue(array.GetValue(index)))
                .ToArray();

        var result = new Dictionary<string, object?>();
        result["$type"] = type.Name;
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                     .Where(property => property.CanRead))
        {
            var jsonName = char.ToLowerInvariant(property.Name[0]) + property.Name[1..];
            result[jsonName] = ToJsonValue(property.GetValue(value));
        }

        return result;
    }

    private static void ValidateFixtureFileName(string fileName)
    {
        if (string.IsNullOrEmpty(fileName) ||
            Path.IsPathRooted(fileName) ||
            fileName.Contains("..", StringComparison.Ordinal) ||
            fileName.Contains('/') || fileName.Contains('\\'))
            throw new ArgumentException("Fixture file names must be single relative path segments.", nameof(fileName));
    }

    private static void WriteAllTextFixture(string directory, string fileName, string content)
    {
        ValidateFixtureFileName(fileName);
        var path = Path.Join(directory, fileName);
        File.WriteAllText(path, content + "\n");
    }

    private static bool RouteMatches(string template, string url, string routePrefix)
    {
        var requestPath = url.Split('?', 2)[0].Trim('/');
        if (routePrefix.Length > 0 &&
            requestPath.StartsWith(routePrefix + "/", StringComparison.OrdinalIgnoreCase))
            requestPath = requestPath[(routePrefix.Length + 1)..];
        else if (string.Equals(requestPath, routePrefix, StringComparison.OrdinalIgnoreCase))
            requestPath = string.Empty;

        var routeSegments = template.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var requestSegments = requestPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (routeSegments.Length != requestSegments.Length)
            return false;

        return routeSegments.Zip(requestSegments).All(pair =>
            pair.First.Length >= 2 &&
            pair.First[0] == '{' &&
            pair.First[^1] == '}'
                ? pair.Second.Length > 0
                : string.Equals(pair.First, pair.Second, StringComparison.OrdinalIgnoreCase));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if ((Directory.Exists(Path.Join(directory.FullName, ".git")) ||
                 File.Exists(Path.Join(directory.FullName, ".git"))) &&
                File.Exists(Path.Join(directory.FullName, "src", "RajFinancial.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find the repository root containing src/RajFinancial.sln.");
    }

    private sealed record FixtureManifest(string Name, string Method, string Url, string Type, string Shape);

    private sealed record RouteDefinition(string Method, string Template, string Type, string Shape);

    private sealed record FixtureCase(
        string Name,
        string Method,
        string Url,
        string Type,
        string Shape,
        object Value,
        Func<byte[]> Serialize)
    {
        public static FixtureCase ForSingle<T>(string name, string method, string url, T value)
            where T : class =>
            new(name, method, url, typeof(T).Name, "single", value,
                () => MemoryPackSerializer.Serialize(value));

        public static FixtureCase ForArray<T>(string name, string method, string url, T[] value) =>
            new(name, method, url, typeof(T).Name, "array", value,
                () => MemoryPackSerializer.Serialize(value));
    }
}
