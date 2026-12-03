using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AzureKyoshi.Api.Options;
using AzureKyoshi.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AzureKyoshi.Api.Services;

public sealed record MicrosoftLearnModuleContent(
    string ResolvedTitle,
    string ContentText,
    List<StudyModuleSourceDto> Sources,
    bool RetrievedViaMcp,
    string? ModuleUrl = null,
    string? ExerciseUrl = null,
    string? ExerciseTitle = null);

public interface IMicrosoftLearnService
{
    Task<MicrosoftLearnModuleContent> FetchModuleContentAsync(
        string moduleName,
        string? certificationCode,
        CancellationToken cancellationToken = default);
}

public sealed partial class MicrosoftLearnMcpService(
    IHttpClientFactory httpClientFactory,
    IOptions<MicrosoftLearnMcpOptions> options,
    ILogger<MicrosoftLearnMcpService> logger)
    : IMicrosoftLearnService
{
    private const int MaxContentCharacters = 28_000;

    // Lightweight in-memory cache of the public Microsoft Learn modules catalog (refreshed every 6 hours)
    private static readonly SemaphoreSlim CatalogLock = new(1, 1);
    private static List<CatalogModuleEntry>? _cachedModules;
    private static DateTime _catalogLoadedAtUtc = DateTime.MinValue;

    public async Task<MicrosoftLearnModuleContent> FetchModuleContentAsync(
        string moduleName,
        string? certificationCode,
        CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        var trimmedModule = moduleName.Trim();
        var searchQuery = string.IsNullOrWhiteSpace(certificationCode)
            ? $"Azure {trimmedModule}"
            : $"Azure {certificationCode.Trim()} {trimmedModule}";

        // 0. Resolve official Microsoft Learn training module URL & Exercise unit link via Learn Catalog API
        CatalogResolvedLinks? catalogLinks = null;
        try
        {
            catalogLinks = await ResolveOfficialCatalogLinksAsync(trimmedModule, certificationCode, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not resolve Microsoft Learn Catalog links for '{Module}'.", trimmedModule);
        }

        // 1. Primary path: Official Microsoft Learn MCP Server (Streamable HTTP)
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(opts.TimeoutSeconds));

            var mcpResult = await FetchViaMcpAsync(trimmedModule, searchQuery, opts, catalogLinks, timeoutCts.Token);
            if (mcpResult is not null && !string.IsNullOrWhiteSpace(mcpResult.ContentText))
            {
                return mcpResult;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Microsoft Learn MCP request failed for '{Module}'. Falling back to Learn Catalog metadata.", trimmedModule);
        }

        // 2. Secondary fallback: Use resolved Microsoft Learn Catalog summary & unit metadata
        if (catalogLinks is not null)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"## {catalogLinks.Title}");
            sb.AppendLine($"Module URL: {catalogLinks.ModuleUrl}");
            if (!string.IsNullOrWhiteSpace(catalogLinks.ExerciseUrl))
            {
                sb.AppendLine($"Exercise URL: {catalogLinks.ExerciseUrl} ({catalogLinks.ExerciseTitle})");
            }
            sb.AppendLine();
            sb.AppendLine(catalogLinks.Summary);

            var sources = new List<StudyModuleSourceDto> { new(catalogLinks.Title, catalogLinks.ModuleUrl) };
            if (!string.IsNullOrWhiteSpace(catalogLinks.ExerciseUrl))
            {
                sources.Add(new StudyModuleSourceDto(catalogLinks.ExerciseTitle ?? "Hands-on Exercise", catalogLinks.ExerciseUrl));
            }

            return new MicrosoftLearnModuleContent(
                ResolvedTitle: catalogLinks.Title,
                ContentText: Truncate(sb.ToString(), MaxContentCharacters),
                Sources: sources,
                RetrievedViaMcp: false,
                ModuleUrl: catalogLinks.ModuleUrl,
                ExerciseUrl: catalogLinks.ExerciseUrl,
                ExerciseTitle: catalogLinks.ExerciseTitle);
        }

        // 3. Offline / sandboxed graceful fallback
        var fallbackUrl = $"https://learn.microsoft.com/en-us/search/?terms={Uri.EscapeDataString(searchQuery)}";
        var fallbackText = $"""
            Module Topic: {trimmedModule}
            Certification Focus: {(string.IsNullOrWhiteSpace(certificationCode) ? "Microsoft Azure" : certificationCode)}

            Note: Live Microsoft Learn MCP content could not be retrieved right now (check outbound internet access to {opts.Endpoint}).
            Study guide generated from requested Azure module topic. Review official Microsoft Learn documentation at {fallbackUrl}.
            """;

        return new MicrosoftLearnModuleContent(
            ResolvedTitle: trimmedModule,
            ContentText: fallbackText,
            Sources: [new StudyModuleSourceDto($"Microsoft Learn Search: {trimmedModule}", fallbackUrl)],
            RetrievedViaMcp: false,
            ModuleUrl: fallbackUrl);
    }

    private async Task<MicrosoftLearnModuleContent?> FetchViaMcpAsync(
        string moduleName,
        string searchQuery,
        MicrosoftLearnMcpOptions opts,
        CatalogResolvedLinks? catalogLinks,
        CancellationToken ct)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(opts.Endpoint),
            Name = "MicrosoftLearnMcp"
        });

        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);
        var tools = await client.ListToolsAsync(cancellationToken: ct);

        var searchTool = tools.FirstOrDefault(t =>
            t.Name.Equals("microsoft_docs_search", StringComparison.OrdinalIgnoreCase))
            ?? tools.FirstOrDefault(t =>
                t.Name.Contains("search", StringComparison.OrdinalIgnoreCase) &&
                t.Name.Contains("docs", StringComparison.OrdinalIgnoreCase));

        var fetchTool = tools.FirstOrDefault(t =>
            t.Name.Equals("microsoft_docs_fetch", StringComparison.OrdinalIgnoreCase))
            ?? tools.FirstOrDefault(t =>
                t.Name.Contains("fetch", StringComparison.OrdinalIgnoreCase));

        var sources = new List<StudyModuleSourceDto>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var contentBuilder = new StringBuilder();
        var resolvedTitle = catalogLinks?.Title ?? moduleName;
        var moduleUrl = catalogLinks?.ModuleUrl;
        var exerciseUrl = catalogLinks?.ExerciseUrl;
        var exerciseTitle = catalogLinks?.ExerciseTitle;

        void AddSource(string title, string url)
        {
            var cleaned = StripTrackingParams(url);
            if (TryValidateLearnUrl(cleaned, out _) && seenUrls.Add(cleaned))
            {
                sources.Add(new StudyModuleSourceDto(string.IsNullOrWhiteSpace(title) ? HumanizeUrlTitle(cleaned) : title, cleaned));
            }
        }

        // If user directly pasted a Microsoft Learn HTTPS URL, fetch it first
        if (TryValidateLearnUrl(moduleName, out var directUri) && fetchTool is not null)
        {
            var cleanDirect = StripTrackingParams(directUri.ToString());
            var fetched = await CallMcpToolAsync(client, fetchTool.Name, ResolveSingleParamArg(fetchTool, cleanDirect, "url"), ct);
            if (!string.IsNullOrWhiteSpace(fetched))
            {
                var extractedTitle = ExtractTitleFromMarkdown(fetched) ?? resolvedTitle;
                AddSource(extractedTitle, cleanDirect);
                moduleUrl ??= cleanDirect;
                TryDetectExerciseFromMarkdown(fetched, moduleUrl, ref exerciseUrl, ref exerciseTitle);

                contentBuilder.AppendLine(fetched);
                return new MicrosoftLearnModuleContent(
                    ResolvedTitle: extractedTitle,
                    ContentText: Truncate(contentBuilder.ToString(), MaxContentCharacters),
                    Sources: sources,
                    RetrievedViaMcp: true,
                    ModuleUrl: moduleUrl,
                    ExerciseUrl: exerciseUrl,
                    ExerciseTitle: exerciseTitle);
            }
        }

        // If Catalog API resolved the exact official training module page, seed it and fetch via MCP first
        if (catalogLinks is not null)
        {
            AddSource(catalogLinks.Title, catalogLinks.ModuleUrl);
            if (!string.IsNullOrWhiteSpace(catalogLinks.ExerciseUrl))
            {
                AddSource(catalogLinks.ExerciseTitle ?? "Hands-on Exercise", catalogLinks.ExerciseUrl);
            }

            if (fetchTool is not null)
            {
                try
                {
                    var modulePage = await CallMcpToolAsync(
                        client,
                        fetchTool.Name,
                        ResolveSingleParamArg(fetchTool, catalogLinks.ModuleUrl, "url"),
                        ct);

                    if (!string.IsNullOrWhiteSpace(modulePage))
                    {
                        contentBuilder.AppendLine($"## Official Microsoft Learn Module: {catalogLinks.Title}");
                        contentBuilder.AppendLine($"Module URL: {catalogLinks.ModuleUrl}");
                        contentBuilder.AppendLine(modulePage);
                        contentBuilder.AppendLine();
                        TryDetectExerciseFromMarkdown(modulePage, catalogLinks.ModuleUrl, ref exerciseUrl, ref exerciseTitle);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not fetch catalog module page {Url} via MCP.", catalogLinks.ModuleUrl);
                }
            }
        }

        if (searchTool is null)
        {
            if (contentBuilder.Length > 0)
            {
                return new MicrosoftLearnModuleContent(
                    resolvedTitle,
                    Truncate(contentBuilder.ToString(), MaxContentCharacters),
                    sources,
                    RetrievedViaMcp: true,
                    ModuleUrl: moduleUrl,
                    ExerciseUrl: exerciseUrl,
                    ExerciseTitle: exerciseTitle);
            }

            logger.LogWarning("Microsoft Learn MCP server did not advertise a docs search tool.");
            return null;
        }

        var searchArgs = ResolveSearchArgs(searchTool, searchQuery);
        var searchRaw = await CallMcpToolAsync(client, searchTool.Name, searchArgs, ct);
        if (!string.IsNullOrWhiteSpace(searchRaw))
        {
            var discoveredLinks = ExtractLearnSources(searchRaw);
            foreach (var link in discoveredLinks.Take(6))
            {
                AddSource(link.Title, link.Url);
            }

            // Use MCP training module URL if catalog lookup didn't find one
            if (string.IsNullOrWhiteSpace(moduleUrl))
            {
                var trainingModuleLink = discoveredLinks.FirstOrDefault(l =>
                    l.Url.Contains("/training/modules/", StringComparison.OrdinalIgnoreCase));
                moduleUrl = trainingModuleLink?.Url ?? discoveredLinks.FirstOrDefault()?.Url;

                if (trainingModuleLink is not null &&
                    !string.IsNullOrWhiteSpace(trainingModuleLink.Title) &&
                    trainingModuleLink.Title.Length >= 5 &&
                    catalogLinks is null)
                {
                    resolvedTitle = trainingModuleLink.Title;
                }
            }

            // Detect exercise link from MCP search results if not yet found
            if (string.IsNullOrWhiteSpace(exerciseUrl))
            {
                var exLink = discoveredLinks.FirstOrDefault(l => IsExerciseLink(l.Url, l.Title));
                if (exLink is not null)
                {
                    exerciseUrl = exLink.Url;
                    exerciseTitle = exLink.Title;
                }
            }

            contentBuilder.AppendLine("## Microsoft Learn Search Excerpts");
            contentBuilder.AppendLine(searchRaw);
            contentBuilder.AppendLine();

            if (fetchTool is not null && discoveredLinks.Count > 0)
            {
                foreach (var source in discoveredLinks.Take(Math.Clamp(opts.MaxFetchedDocs, 1, 4)))
                {
                    if (contentBuilder.Length >= MaxContentCharacters)
                    {
                        break;
                    }

                    if (catalogLinks is not null &&
                        source.Url.Equals(catalogLinks.ModuleUrl, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    try
                    {
                        var pageText = await CallMcpToolAsync(
                            client,
                            fetchTool.Name,
                            ResolveSingleParamArg(fetchTool, source.Url, "url"),
                            ct);

                        if (!string.IsNullOrWhiteSpace(pageText))
                        {
                            contentBuilder.AppendLine($"## Official Documentation: {source.Title}");
                            contentBuilder.AppendLine($"Source: {source.Url}");
                            contentBuilder.AppendLine(pageText);
                            contentBuilder.AppendLine();
                            TryDetectExerciseFromMarkdown(pageText, moduleUrl, ref exerciseUrl, ref exerciseTitle);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogDebug(ex, "Could not fetch full doc page {Url} via MCP.", source.Url);
                    }
                }
            }
        }

        if (contentBuilder.Length == 0)
        {
            return null;
        }

        if (sources.Count == 0)
        {
            var fallbackSearch = $"https://learn.microsoft.com/en-us/search/?terms={Uri.EscapeDataString(searchQuery)}";
            AddSource($"Microsoft Learn: {moduleName}", fallbackSearch);
            moduleUrl ??= fallbackSearch;
        }

        return new MicrosoftLearnModuleContent(
            ResolvedTitle: resolvedTitle,
            ContentText: Truncate(contentBuilder.ToString(), MaxContentCharacters),
            Sources: sources,
            RetrievedViaMcp: true,
            ModuleUrl: moduleUrl is null ? null : StripTrackingParams(moduleUrl),
            ExerciseUrl: exerciseUrl is null ? null : StripTrackingParams(exerciseUrl),
            ExerciseTitle: exerciseTitle);
    }

    private async Task<CatalogResolvedLinks?> ResolveOfficialCatalogLinksAsync(
        string moduleName,
        string? certificationCode,
        CancellationToken ct)
    {
        var catalog = await GetOrLoadCatalogModulesAsync(ct);
        if (catalog.Count == 0)
        {
            return null;
        }

        var normalizedQuery = NormalizeForMatch(moduleName);
        CatalogModuleEntry? bestMatch = null;

        // 1. Direct URL match if user pasted a learn.microsoft.com/training/modules/... URL
        if (TryValidateLearnUrl(moduleName, out var directUri))
        {
            var cleanDirect = StripTrackingParams(directUri.ToString()).TrimEnd('/');
            bestMatch = catalog.FirstOrDefault(m =>
                m.CleanUrl.TrimEnd('/').Equals(cleanDirect, StringComparison.OrdinalIgnoreCase) ||
                cleanDirect.StartsWith(m.CleanUrl.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
        }

        // 2. Exact title match (handles all AI-103 Study Plan selections instantaneously!)
        bestMatch ??= catalog.FirstOrDefault(m =>
            NormalizeForMatch(m.Title).Equals(normalizedQuery, StringComparison.Ordinal));

        // 3. Contains / high-confidence keyword match
        if (bestMatch is null)
        {
            var keywords = Tokenize(moduleName + " " + certificationCode);
            var scored = catalog
                .Select(m =>
                {
                    var normTitle = NormalizeForMatch(m.Title);
                    var score = 0;
                    if (normTitle.Contains(normalizedQuery, StringComparison.Ordinal) ||
                        normalizedQuery.Contains(normTitle, StringComparison.Ordinal))
                    {
                        score += 25;
                    }

                    var titleHits = keywords.Count(k => m.Title.Contains(k, StringComparison.OrdinalIgnoreCase));
                    var summaryHits = keywords.Count(k => m.Summary.Contains(k, StringComparison.OrdinalIgnoreCase));
                    score += (titleHits * 4) + summaryHits;
                    return (Entry: m, Score: score, TitleHits: titleHits);
                })
                .Where(x => x.Score >= 8 && (x.TitleHits >= 2 || x.Score >= 25))
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();

            bestMatch = scored.Entry;
        }

        if (bestMatch is null)
        {
            return null;
        }

        string? exerciseUrl = null;
        string? exerciseTitle = null;

        // Inspect module units for an exercise / lab / challenge unit
        var exerciseUnitUid = bestMatch.UnitUids.FirstOrDefault(IsExerciseUnitUid);
        if (!string.IsNullOrWhiteSpace(exerciseUnitUid))
        {
            var unitInfo = await FetchCatalogUnitAsync(exerciseUnitUid, ct);
            if (unitInfo is not null)
            {
                exerciseUrl = unitInfo.Value.Url;
                exerciseTitle = unitInfo.Value.Title;
            }
            else
            {
                // Fallback URL construction from unit UID tail segment (e.g. "...4-exercise-...")
                var slug = exerciseUnitUid.Split('.').LastOrDefault();
                if (!string.IsNullOrWhiteSpace(slug))
                {
                    exerciseUrl = $"{bestMatch.CleanUrl.TrimEnd('/')}/{slug}";
                    exerciseTitle = HumanizeUrlTitle(exerciseUrl);
                }
            }
        }

        return new CatalogResolvedLinks(
            Title: bestMatch.Title,
            Summary: bestMatch.Summary,
            ModuleUrl: bestMatch.CleanUrl,
            ExerciseUrl: exerciseUrl,
            ExerciseTitle: exerciseTitle);
    }

    private async Task<List<CatalogModuleEntry>> GetOrLoadCatalogModulesAsync(CancellationToken ct)
    {
        if (_cachedModules is not null && DateTime.UtcNow - _catalogLoadedAtUtc < TimeSpan.FromHours(6))
        {
            return _cachedModules;
        }

        await CatalogLock.WaitAsync(ct);
        try
        {
            if (_cachedModules is not null && DateTime.UtcNow - _catalogLoadedAtUtc < TimeSpan.FromHours(6))
            {
                return _cachedModules;
            }

            var http = httpClientFactory.CreateClient("MicrosoftLearnCatalog");
            using var response = await http.GetAsync(
                "https://learn.microsoft.com/api/catalog/?locale=en-us&type=modules",
                ct);

            if (!response.IsSuccessStatusCode)
            {
                return _cachedModules ?? [];
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("modules", out var modules) || modules.ValueKind != JsonValueKind.Array)
            {
                return _cachedModules ?? [];
            }

            var list = new List<CatalogModuleEntry>();
            foreach (var item in modules.EnumerateArray())
            {
                var uid = item.TryGetProperty("uid", out var uIdProp) ? uIdProp.GetString() ?? "" : "";
                var title = item.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "" : "";
                var summary = item.TryGetProperty("summary", out var sProp) ? sProp.GetString() ?? "" : "";
                var rawUrl = item.TryGetProperty("url", out var urlProp) ? urlProp.GetString() ?? "" : "";
                var cleanUrl = StripTrackingParams(rawUrl);

                if (string.IsNullOrWhiteSpace(title) || !TryValidateLearnUrl(cleanUrl, out _))
                {
                    continue;
                }

                var unitUids = new List<string>();
                if (item.TryGetProperty("units", out var unitsProp) && unitsProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var unitEl in unitsProp.EnumerateArray())
                    {
                        if (unitEl.ValueKind == JsonValueKind.String)
                        {
                            var str = unitEl.GetString();
                            if (!string.IsNullOrWhiteSpace(str)) unitUids.Add(str);
                        }
                        else if (unitEl.ValueKind == JsonValueKind.Object &&
                                 unitEl.TryGetProperty("uid", out var nestedUid) &&
                                 nestedUid.ValueKind == JsonValueKind.String)
                        {
                            var str = nestedUid.GetString();
                            if (!string.IsNullOrWhiteSpace(str)) unitUids.Add(str);
                        }
                    }
                }

                list.Add(new CatalogModuleEntry(uid, title, summary, cleanUrl, unitUids));
            }

            _cachedModules = list;
            _catalogLoadedAtUtc = DateTime.UtcNow;
            return list;
        }
        finally
        {
            CatalogLock.Release();
        }
    }

    private async Task<(string Title, string Url)?> FetchCatalogUnitAsync(string unitUid, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient("MicrosoftLearnCatalog");
            var endpoint = $"https://learn.microsoft.com/api/catalog/?locale=en-us&type=units&uid={Uri.EscapeDataString(unitUid)}";
            using var response = await http.GetAsync(endpoint, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("units", out var units) || units.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var unit in units.EnumerateArray())
            {
                var rawUrl = unit.TryGetProperty("url", out var urlProp) ? urlProp.GetString() ?? "" : "";
                var title = unit.TryGetProperty("title", out var titleProp) ? titleProp.GetString() ?? "" : "";
                var cleanUrl = StripTrackingParams(rawUrl);

                if (TryValidateLearnUrl(cleanUrl, out _))
                {
                    return (string.IsNullOrWhiteSpace(title) ? HumanizeUrlTitle(cleanUrl) : title, cleanUrl);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not fetch catalog unit '{UnitUid}'.", unitUid);
        }

        return null;
    }

    private static void TryDetectExerciseFromMarkdown(
        string markdown,
        string? moduleUrl,
        ref string? exerciseUrl,
        ref string? exerciseTitle)
    {
        if (!string.IsNullOrWhiteSpace(exerciseUrl))
        {
            return;
        }

        foreach (Match match in MarkdownLinkRegex().Matches(markdown))
        {
            var title = match.Groups[1].Value.Trim();
            var url = StripTrackingParams(match.Groups[2].Value.Trim());
            if (TryValidateLearnUrl(url, out _) && IsExerciseLink(url, title))
            {
                exerciseUrl = url;
                exerciseTitle = string.IsNullOrWhiteSpace(title) ? HumanizeUrlTitle(url) : title;
                return;
            }
        }

        // Also detect relative exercise links on a fetched module page (e.g. [Exercise - ...](4-exercise-...))
        if (!string.IsNullOrWhiteSpace(moduleUrl) && TryValidateLearnUrl(moduleUrl, out var baseUri))
        {
            foreach (Match match in RelativeMarkdownLinkRegex().Matches(markdown))
            {
                var title = match.Groups[1].Value.Trim();
                var relPath = match.Groups[2].Value.Trim();
                if (relPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) || relPath.StartsWith('#'))
                {
                    continue;
                }

                if (IsExerciseLink(relPath, title))
                {
                    var normalizedBase = new Uri(baseUri.ToString().TrimEnd('/') + "/");
                    if (Uri.TryCreate(normalizedBase, relPath, out var resolved) &&
                        TryValidateLearnUrl(resolved.ToString(), out _))
                    {
                        exerciseUrl = StripTrackingParams(resolved.ToString());
                        exerciseTitle = string.IsNullOrWhiteSpace(title) ? HumanizeUrlTitle(exerciseUrl) : title;
                        return;
                    }
                }
            }
        }
    }

    private static bool IsExerciseUnitUid(string uid)
    {
        var lower = uid.ToLowerInvariant();
        return lower.Contains("exercise") ||
               lower.Contains("-lab") ||
               lower.Contains(".lab") ||
               lower.Contains("challenge") ||
               lower.Contains("hands-on") ||
               lower.Contains("sandbox");
    }

    private static bool IsExerciseLink(string url, string? title)
    {
        var combined = $"{url} {title}".ToLowerInvariant();
        return combined.Contains("exercise") ||
               combined.Contains("/lab") ||
               combined.Contains("-lab") ||
               combined.Contains("challenge-project");
    }

    private static Dictionary<string, object?> ResolveSearchArgs(McpClientTool tool, string query)
    {
        var paramName = FindFirstSchemaProperty(tool.JsonSchema, "query", "question", "search", "terms") ?? "query";
        return new Dictionary<string, object?> { [paramName] = query };
    }

    private static Dictionary<string, object?> ResolveSingleParamArg(McpClientTool tool, string value, string preferred)
    {
        var paramName = FindFirstSchemaProperty(tool.JsonSchema, preferred, "uri", "link") ?? preferred;
        return new Dictionary<string, object?> { [paramName] = value };
    }

    private static string? FindFirstSchemaProperty(JsonElement schema, params string[] preferredNames)
    {
        if (schema.ValueKind != JsonValueKind.Object ||
            !schema.TryGetProperty("properties", out var props) ||
            props.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var available = props.EnumerateObject().Select(p => p.Name).ToList();
        foreach (var preferred in preferredNames)
        {
            var match = available.FirstOrDefault(a => a.Equals(preferred, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return available.FirstOrDefault();
    }

    private static async Task<string> CallMcpToolAsync(
        McpClient client,
        string toolName,
        Dictionary<string, object?> args,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(toolName, args, cancellationToken: ct);
        var parts = result.Content
            .OfType<TextContentBlock>()
            .Select(b => b.Text)
            .Where(t => !string.IsNullOrWhiteSpace(t));

        return string.Join("\n\n", parts);
    }

    private static List<StudyModuleSourceDto> ExtractLearnSources(string raw)
    {
        var results = new List<StudyModuleSourceDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var doc = JsonDocument.Parse(raw);
            CollectJsonSources(doc.RootElement, results, seen);
        }
        catch (JsonException)
        {
            // Not pure JSON; parse markdown links and raw URLs
        }

        foreach (Match match in MarkdownLinkRegex().Matches(raw))
        {
            var title = match.Groups[1].Value.Trim();
            var url = StripTrackingParams(match.Groups[2].Value.Trim());
            if (TryValidateLearnUrl(url, out _) && seen.Add(url))
            {
                results.Add(new StudyModuleSourceDto(string.IsNullOrWhiteSpace(title) ? url : title, url));
            }
        }

        foreach (Match match in LearnUrlRegex().Matches(raw))
        {
            var url = StripTrackingParams(match.Value.TrimEnd('.', ',', ')', ']', '"', '\''));
            if (TryValidateLearnUrl(url, out _) && seen.Add(url))
            {
                results.Add(new StudyModuleSourceDto(HumanizeUrlTitle(url), url));
            }
        }

        return results;
    }

    private static bool TryValidateLearnUrl(string? candidate, out Uri validUri)
    {
        if (Uri.TryCreate(candidate?.Trim(), UriKind.Absolute, out var parsed) &&
            parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            parsed.Host.Equals("learn.microsoft.com", StringComparison.OrdinalIgnoreCase))
        {
            validUri = parsed;
            return true;
        }

        validUri = null!;
        return false;
    }

    private static string StripTrackingParams(string url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri))
        {
            return url?.Trim() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(uri.Query))
        {
            return uri.ToString();
        }

        // Preserve ?terms= on search URLs, strip ?WT.mc_id=... tracking parameters from module/unit links
        if (uri.Query.Contains("WT.mc_id=", StringComparison.OrdinalIgnoreCase))
        {
            var builder = new UriBuilder(uri) { Query = string.Empty };
            return builder.Uri.ToString();
        }

        return uri.ToString();
    }

    private static void CollectJsonSources(JsonElement element, List<StudyModuleSourceDto> results, HashSet<string> seen)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectJsonSources(item, results, seen);
            }
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string? url = null;
        string? title = null;

        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var val = prop.Value.GetString();
                if (string.IsNullOrWhiteSpace(val)) continue;

                if ((prop.Name.Equals("contentUrl", StringComparison.OrdinalIgnoreCase) ||
                     prop.Name.Equals("url", StringComparison.OrdinalIgnoreCase) ||
                     prop.Name.Equals("link", StringComparison.OrdinalIgnoreCase)) &&
                    TryValidateLearnUrl(val, out _))
                {
                    url = StripTrackingParams(val);
                }
                else if (prop.Name.Equals("title", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("name", StringComparison.OrdinalIgnoreCase))
                {
                    title = val;
                }
            }
            else if (prop.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                CollectJsonSources(prop.Value, results, seen);
            }
        }

        if (!string.IsNullOrWhiteSpace(url) && seen.Add(url))
        {
            results.Add(new StudyModuleSourceDto(string.IsNullOrWhiteSpace(title) ? HumanizeUrlTitle(url) : title, url));
        }
    }

    private static string? ExtractTitleFromMarkdown(string markdown)
    {
        var firstHeading = markdown
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal));
        return firstHeading is null ? null : firstHeading[2..].Trim();
    }

    private static string HumanizeUrlTitle(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        var segment = uri.Segments.LastOrDefault(s => s != "/")?.Trim('/') ?? "Microsoft Learn Doc";
        var cleaned = segment.Replace('-', ' ').Replace('_', ' ');
        return cleaned.Length > 0 ? char.ToUpperInvariant(cleaned[0]) + cleaned[1..] : "Microsoft Learn Doc";
    }

    private static string NormalizeForMatch(string text) =>
        string.Join(' ', WordRegex().Matches(text.ToLowerInvariant()).Select(m => m.Value));

    private static List<string> Tokenize(string input) =>
        WordRegex().Matches(input.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(w => w.Length >= 3 && w is not ("the" or "and" or "for" or "with" or "azure" or "microsoft"))
            .Distinct()
            .ToList();

    private static string Truncate(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[..maxChars] + "\n\n[Content truncated for prompt window]";

    private sealed record CatalogModuleEntry(
        string Uid,
        string Title,
        string Summary,
        string CleanUrl,
        List<string> UnitUids);

    private sealed record CatalogResolvedLinks(
        string Title,
        string Summary,
        string ModuleUrl,
        string? ExerciseUrl,
        string? ExerciseTitle);

    [GeneratedRegex(@"\[([^\]]+)\]\((https://learn\.microsoft\.com[^\s\)]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex MarkdownLinkRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^\s\)]+)\)")]
    private static partial Regex RelativeMarkdownLinkRegex();

    [GeneratedRegex(@"https://learn\.microsoft\.com/[^\s""'<>)\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex LearnUrlRegex();

    [GeneratedRegex(@"[a-z0-9\-]+")]
    private static partial Regex WordRegex();
}
