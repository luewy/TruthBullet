using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TruthBullet.Models;

namespace TruthBullet.Services;

public interface IWorkshopService
{
    string? ExtractCollectionId(string? rawInput);
    HashSet<string> ScanInstalledWorkshopIds(string? gmodPath);
    Task<HashSet<string>> ScanInstalledWorkshopIdsAsync(string? gmodPath, CancellationToken ct = default);
    Task<WorkshopCollectionResult> FetchCollectionAsync(string rawInput, string? gmodPath, CancellationToken ct = default);
    bool IsAutoMountInstalled(string? gmodPath);
    OperationResult SyncAutoMountLua(string gmodPath, string collectionId, IReadOnlyList<string> addonIds, bool enabled);
}

public partial class WorkshopService : IWorkshopService
{
    private const string CollectionDetailsUrl = "https://api.steampowered.com/ISteamRemoteStorage/GetCollectionDetails/v1/";
    private const string FileDetailsUrl = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";
    private const string StartMarker = "-- [TruthBullet-Workshop-Start]";
    private const string EndMarker = "-- [TruthBullet-Workshop-End]";
    private const string EscMenuStartMarker = "-- [TruthBullet-Start]";
    private const string WorkshopLuaFileName = "truthbullet_workshop.lua";
    private const string BackupFileName = "menu.lua.truthbullet.bak";
    private const int MetadataBatchSize = 50;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly IGModFileService _fileService;

    public WorkshopService(IGModFileService fileService)
    {
        _fileService = fileService;
    }

    public string? ExtractCollectionId(string? rawInput)
    {
        var trimmed = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;

        if (PureIdRegex().IsMatch(trimmed))
            return trimmed;

        var match = CollectionUrlIdRegex().Match(trimmed);
        return match.Success ? match.Groups[1].Value : null;
    }

    public Task<HashSet<string>> ScanInstalledWorkshopIdsAsync(string? gmodPath, CancellationToken ct = default)
        => Task.Run(() => ScanInstalledWorkshopIdsCore(gmodPath, ct), ct);

    public HashSet<string> ScanInstalledWorkshopIds(string? gmodPath)
        => ScanInstalledWorkshopIdsCore(gmodPath, CancellationToken.None);

    private HashSet<string> ScanInstalledWorkshopIdsCore(string? gmodPath, CancellationToken ct)
    {
        var installed = new HashSet<string>(StringComparer.Ordinal);
        if (!_fileService.IsValidGModPath(gmodPath))
            return installed;

        var root = gmodPath!.Trim();

        // 1. Steam Workshop content folders: game library + sibling Steam libraries from libraryfolders.vdf
        var workshopDirs = new List<string>();
        var seenDirs = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        try
        {
            var primaryWorkshop = Path.GetFullPath(Path.Combine(root, "..", "..", "workshop", "content", "4000"));
            if (seenDirs.Add(primaryWorkshop))
                workshopDirs.Add(primaryWorkshop);
        }
        catch { }

        foreach (var lib in _fileService.GetSteamLibraryPaths())
        {
            try
            {
                var candidate = Path.GetFullPath(Path.Combine(lib, "steamapps", "workshop", "content", "4000"));
                if (seenDirs.Add(candidate))
                    workshopDirs.Add(candidate);
            }
            catch { }
        }

        foreach (var workshopDir in workshopDirs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!Directory.Exists(workshopDir))
                    continue;

                foreach (var dir in Directory.EnumerateDirectories(workshopDir))
                {
                    ct.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(dir);
                    if (!PureIdRegex().IsMatch(name) || installed.Contains(name))
                        continue;

                    try
                    {
                        if (Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any())
                        {
                            installed.Add(name);
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { }
        }

        // 2. Legacy/local addons folder: garrysmod/addons/*_<id>.gma or <id>.gma
        ct.ThrowIfCancellationRequested();
        try
        {
            var addonsDir = Path.Combine(root, "garrysmod", "addons");
            if (Directory.Exists(addonsDir))
            {
                foreach (var file in Directory.EnumerateFiles(addonsDir, "*.gma"))
                {
                    ct.ThrowIfCancellationRequested();
                    var fileName = Path.GetFileName(file);
                    var match = AddonGmaIdRegex().Match(fileName);
                    if (match.Success)
                    {
                        installed.Add(match.Groups[1].Value);
                    }
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { }

        // 3. Workshop cache folder: garrysmod/cache/workshop/<id>.gma|.cache
        ct.ThrowIfCancellationRequested();
        try
        {
            var cacheDir = Path.Combine(root, "garrysmod", "cache", "workshop");
            if (Directory.Exists(cacheDir))
            {
                foreach (var file in Directory.EnumerateFiles(cacheDir))
                {
                    ct.ThrowIfCancellationRequested();
                    var fileName = Path.GetFileName(file);
                    var match = CacheWorkshopIdRegex().Match(fileName);
                    if (match.Success)
                    {
                        installed.Add(match.Groups[1].Value);
                    }
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { }

        return installed;
    }

    public async Task<WorkshopCollectionResult> FetchCollectionAsync(
        string rawInput,
        string? gmodPath,
        CancellationToken ct = default)
    {
        var collectionId = ExtractCollectionId(rawInput);
        if (string.IsNullOrEmpty(collectionId))
        {
            return new WorkshopCollectionResult(
                false,
                string.Empty,
                string.Empty,
                [],
                0,
                0,
                "Укажите корректную ссылку или числовой ID коллекции Steam Workshop.",
                StatusSeverity.Warning);
        }

        List<string> childIds = [];
        var htmlTitles = new Dictionary<string, string>(StringComparer.Ordinal);
        string collectionTitle = string.Empty;
        string? networkError = null;

        // Step 1: Steam Web API GetCollectionDetails
        try
        {
            childIds = await FetchCollectionChildrenViaApiAsync(collectionId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            networkError = ex.Message;
        }

        // Step 2: Public Workshop HTML fallback when API fails or returns empty
        if (childIds.Count == 0)
        {
            try
            {
                var (htmlTitle, htmlIds, itemTitles) = await FetchCollectionViaHtmlAsync(collectionId, ct);
                if (!string.IsNullOrWhiteSpace(htmlTitle))
                {
                    collectionTitle = htmlTitle;
                }

                foreach (var id in htmlIds)
                {
                    if (!childIds.Contains(id, StringComparer.Ordinal))
                    {
                        childIds.Add(id);
                    }
                }

                foreach (var kv in itemTitles)
                {
                    htmlTitles[kv.Key] = kv.Value;
                }

                networkError = null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                networkError ??= ex.Message;
            }
        }

        if (childIds.Count == 0)
        {
            var message = networkError is not null
                ? $"Не удалось загрузить коллекцию из Steam ({networkError}). Проверьте подключение к интернету."
                : "Коллекция пуста, приватна или не найдена. Проверьте, что у коллекции видимость «Открытый» или «Доступный по ссылке».";

            return new WorkshopCollectionResult(
                false,
                collectionId,
                collectionTitle,
                [],
                0,
                0,
                message,
                networkError is not null ? StatusSeverity.Error : StatusSeverity.Warning);
        }

        // Step 3: Fetch metadata (collection title + addon titles & sizes) in batches of 50
        var metadata = new Dictionary<string, (string Title, long FileSize)>(StringComparer.Ordinal);
        try
        {
            var allIdsToQuery = new List<string>(childIds.Count + 1) { collectionId };
            allIdsToQuery.AddRange(childIds);

            for (int i = 0; i < allIdsToQuery.Count; i += MetadataBatchSize)
            {
                ct.ThrowIfCancellationRequested();
                var batch = allIdsToQuery.Skip(i).Take(MetadataBatchSize).ToList();
                var batchResult = await FetchFileDetailsBatchAsync(batch, ct);
                foreach (var kv in batchResult)
                {
                    metadata[kv.Key] = kv.Value;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Best-effort metadata fetch; fall back to HTML titles or placeholder labels.
        }

        // Backfill missing addon titles from public Workshop HTML when the Web API omits them.
        var hasMissingTitle = childIds.Any(id =>
            !(metadata.TryGetValue(id, out var m) && !string.IsNullOrWhiteSpace(m.Title)) &&
            !(htmlTitles.TryGetValue(id, out var h) && !string.IsNullOrWhiteSpace(h)));

        if (hasMissingTitle)
        {
            try
            {
                var (htmlTitle, _, itemTitles) = await FetchCollectionViaHtmlAsync(collectionId, ct);
                if (string.IsNullOrWhiteSpace(collectionTitle) && !string.IsNullOrWhiteSpace(htmlTitle))
                {
                    collectionTitle = htmlTitle;
                }

                foreach (var kv in itemTitles)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value))
                    {
                        htmlTitles[kv.Key] = kv.Value;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Best-effort title backfill only.
            }
        }

        if (metadata.TryGetValue(collectionId, out var colMeta) && !string.IsNullOrWhiteSpace(colMeta.Title))
        {
            collectionTitle = colMeta.Title;
        }

        if (string.IsNullOrWhiteSpace(collectionTitle))
        {
            collectionTitle = $"Коллекция #{collectionId}";
        }

        // Step 4: Cross-check local installed addons asynchronously
        var installedIds = await ScanInstalledWorkshopIdsAsync(gmodPath, ct);
        var built = new List<WorkshopAddonItem>(childIds.Count);
        long totalSize = 0;
        int installedCount = 0;

        foreach (var id in childIds)
        {
            string title = metadata.TryGetValue(id, out var meta) && !string.IsNullOrWhiteSpace(meta.Title)
                ? meta.Title
                : htmlTitles.TryGetValue(id, out var fallbackTitle) && !string.IsNullOrWhiteSpace(fallbackTitle)
                    ? fallbackTitle
                    : $"Аддон #{id}";

            long fileSize = metadata.TryGetValue(id, out var sizeMeta) ? Math.Max(0, sizeMeta.FileSize) : 0;
            bool isInstalled = installedIds.Contains(id);

            totalSize += fileSize;
            if (isInstalled)
                installedCount++;

            built.Add(new WorkshopAddonItem
            {
                Id = id,
                Title = title,
                FileSizeBytes = fileSize,
                IsInstalled = isInstalled,
                FileSizeDisplay = fileSize > 0 ? _fileService.FormatBytes(fileSize) : "—"
            });
        }

        // Missing addons first, then installed, preserving relative order inside each group.
        var ordered = built
            .OrderBy(a => a.IsInstalled ? 1 : 0)
            .ToList();

        var totalText = totalSize > 0 ? $", ~{_fileService.FormatBytes(totalSize)}" : string.Empty;
        var summary = installedCount == ordered.Count
            ? $"Все {ordered.Count} аддонов из «{collectionTitle}» уже установлены{totalText}."
            : $"Загружено аддонов: {ordered.Count} (установлено: {installedCount}, не хватает: {ordered.Count - installedCount}{totalText}).";

        var severity = installedCount == ordered.Count ? StatusSeverity.Success : StatusSeverity.Info;

        return new WorkshopCollectionResult(
            true,
            collectionId,
            collectionTitle,
            ordered,
            installedCount,
            totalSize,
            summary,
            severity);
    }

    public bool IsAutoMountInstalled(string? gmodPath)
    {
        if (!_fileService.IsValidGModPath(gmodPath))
            return false;

        try
        {
            var menuDir = GetMenuDirectory(gmodPath!);
            var modulePath = Path.Combine(menuDir, WorkshopLuaFileName);
            var entryPath = Path.Combine(menuDir, "menu.lua");

            if (!File.Exists(modulePath) || !File.Exists(entryPath))
                return false;

            var content = File.ReadAllText(entryPath, Utf8NoBom);
            return content.Contains(StartMarker, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public OperationResult SyncAutoMountLua(
        string gmodPath,
        string collectionId,
        IReadOnlyList<string> addonIds,
        bool enabled)
    {
        if (!_fileService.IsValidGModPath(gmodPath))
        {
            return new OperationResult(
                false,
                "Папка Garry's Mod не найдена. Укажите путь в настройках.",
                StatusSeverity.Warning);
        }

        try
        {
            var menuDir = GetMenuDirectory(gmodPath);
            var entryPath = Path.Combine(menuDir, "menu.lua");
            var backupPath = Path.Combine(menuDir, BackupFileName);
            var modulePath = Path.Combine(menuDir, WorkshopLuaFileName);

            if (!File.Exists(entryPath))
            {
                return new OperationResult(
                    false,
                    "Файл garrysmod/lua/menu/menu.lua не найден.",
                    StatusSeverity.Error);
            }

            if (!enabled)
            {
                if (File.Exists(modulePath))
                {
                    File.Delete(modulePath);
                }

                var entryContent = File.ReadAllText(entryPath, Utf8NoBom);
                var cleaned = RemoveMarkedBlock(entryContent);
                var keepBackup = entryContent.Contains(EscMenuStartMarker, StringComparison.Ordinal);
                if (cleaned is not null)
                {
                    File.WriteAllText(entryPath, cleaned, Utf8NoBom);
                    keepBackup = cleaned.Contains(EscMenuStartMarker, StringComparison.Ordinal);
                }

                if (!keepBackup && File.Exists(backupPath))
                {
                    File.Delete(backupPath);
                }

                return new OperationResult(
                    true,
                    "Автоподгрузка коллекции Мастерской отключена.",
                    StatusSeverity.Info);
            }

            var safeIds = addonIds
                .Select(id => (id ?? string.Empty).Trim())
                .Where(id => id.Length > 0 && id.All(char.IsAsciiDigit))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (safeIds.Count == 0)
            {
                return new OperationResult(
                    false,
                    "Сначала загрузите коллекцию Мастерской, чтобы получить список ID аддонов.",
                    StatusSeverity.Warning);
            }

            var safeCollectionId = (collectionId ?? string.Empty).Trim();
            if (!safeCollectionId.All(char.IsAsciiDigit))
            {
                safeCollectionId = string.Empty;
            }

            if (!File.Exists(backupPath))
            {
                File.Copy(entryPath, backupPath, overwrite: false);
            }

            var luaScript = BuildWorkshopLuaScript(safeCollectionId, safeIds);
            File.WriteAllText(modulePath, luaScript, Utf8NoBom);

            var currentEntry = File.ReadAllText(entryPath, Utf8NoBom);
            if (!currentEntry.Contains(StartMarker, StringComparison.Ordinal))
            {
                var block = $"\n{StartMarker}\ninclude( \"{WorkshopLuaFileName}\" )\n{EndMarker}\n";
                File.WriteAllText(entryPath, currentEntry.TrimEnd() + "\n" + block, Utf8NoBom);
            }

            return new OperationResult(
                true,
                $"Автоподгрузка Мастерской включена ({safeIds.Count} аддонов в garrysmod/lua/menu/{WorkshopLuaFileName}).",
                StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            return new OperationResult(
                false,
                $"Не удалось обновить модуль Мастерской: {ex.Message}",
                StatusSeverity.Error);
        }
    }

    private static string BuildWorkshopLuaScript(string collectionId, IReadOnlyList<string> addonIds)
    {
        var sb = new StringBuilder();
        sb.AppendLine("-- TruthBullet Workshop Auto-Mount Module (MENU realm)");
        sb.AppendLine("-- Collection ID: " + (string.IsNullOrEmpty(collectionId) ? "custom" : collectionId));
        sb.AppendLine();
        sb.AppendLine("if not MENU_DLL then return end");
        sb.AppendLine();
        sb.AppendLine("local TB_WORKSHOP_IDS = {");
        foreach (var id in addonIds)
        {
            sb.AppendLine($"    \"{id}\",");
        }
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("local function TB_MountMissingWorkshop()");
        sb.AppendLine("    if not steamworks or not steamworks.DownloadUGC or not game or not game.MountGMA then");
        sb.AppendLine("        print(\"[TruthBullet] Workshop API unavailable in this environment.\")");
        sb.AppendLine("        return");
        sb.AppendLine("    end");
        sb.AppendLine();
        sb.AppendLine("    local queue = {}");
        sb.AppendLine("    for _, id in ipairs(TB_WORKSHOP_IDS) do");
        sb.AppendLine("        local subscribed = steamworks.IsSubscribed and steamworks.IsSubscribed(id)");
        sb.AppendLine("        if not subscribed then");
        sb.AppendLine("            queue[#queue + 1] = id");
        sb.AppendLine("        end");
        sb.AppendLine("    end");
        sb.AppendLine();
        sb.AppendLine("    if #queue == 0 then");
        sb.AppendLine("        print(\"[TruthBullet] All collection addons are already subscribed.\")");
        sb.AppendLine("        return");
        sb.AppendLine("    end");
        sb.AppendLine();
        sb.AppendLine("    print(\"[TruthBullet] Downloading and mounting \" .. tostring(#queue) .. \" missing Workshop addons...\")");
        sb.AppendLine();
        sb.AppendLine("    local index = 0");
        sb.AppendLine("    local function DownloadNext()");
        sb.AppendLine("        index = index + 1");
        sb.AppendLine("        local id = queue[index]");
        sb.AppendLine("        if not id then");
        sb.AppendLine("            print(\"[TruthBullet] Workshop collection mount complete.\")");
        sb.AppendLine("            return");
        sb.AppendLine("        end");
        sb.AppendLine();
        sb.AppendLine("        steamworks.DownloadUGC(id, function(path)");
        sb.AppendLine("            if path and path ~= \"\" then");
        sb.AppendLine("                local ok = game.MountGMA(path)");
        sb.AppendLine("                if ok then");
        sb.AppendLine("                    print(\"[TruthBullet] Mounted addon \" .. id)");
        sb.AppendLine("                else");
        sb.AppendLine("                    print(\"[TruthBullet] Failed to mount addon \" .. id)");
        sb.AppendLine("                end");
        sb.AppendLine("            else");
        sb.AppendLine("                print(\"[TruthBullet] Failed to download addon \" .. id)");
        sb.AppendLine("            end");
        sb.AppendLine("            timer.Simple(0.15, DownloadNext)");
        sb.AppendLine("        end)");
        sb.AppendLine("    end");
        sb.AppendLine();
        sb.AppendLine("    DownloadNext()");
        sb.AppendLine("end");
        sb.AppendLine();
        sb.AppendLine("timer.Simple(2.5, TB_MountMissingWorkshop)");
        return sb.ToString();
    }

    private static async Task<List<string>> FetchCollectionChildrenViaApiAsync(string collectionId, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["collectioncount"] = "1",
            ["publishedfileids[0]"] = collectionId
        });

        using var response = await Http.PostAsync(CollectionDetailsUrl, content, ct);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var ids = new List<string>();
        if (!doc.RootElement.TryGetProperty("response", out var respEl) ||
            !respEl.TryGetProperty("collectiondetails", out var colArray) ||
            colArray.ValueKind != JsonValueKind.Array ||
            colArray.GetArrayLength() == 0)
        {
            return ids;
        }

        var first = colArray[0];
        if (!first.TryGetProperty("children", out var childrenEl) ||
            childrenEl.ValueKind != JsonValueKind.Array)
        {
            return ids;
        }

        foreach (var child in childrenEl.EnumerateArray())
        {
            if (child.TryGetProperty("publishedfileid", out var idEl))
            {
                var rawId = idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString()
                    : idEl.GetRawText();

                var clean = (rawId ?? string.Empty).Trim().Trim('"');
                if (PureIdRegex().IsMatch(clean) && !ids.Contains(clean, StringComparer.Ordinal))
                {
                    ids.Add(clean);
                }
            }
        }

        return ids;
    }

    private static async Task<(string Title, List<string> Ids, Dictionary<string, string> ItemTitles)> FetchCollectionViaHtmlAsync(
        string collectionId,
        CancellationToken ct)
    {
        var url = $"https://steamcommunity.com/sharedfiles/filedetails/?id={collectionId}";
        var html = await Http.GetStringAsync(url, ct);

        var collectionTitle = string.Empty;
        var titleMatch = HtmlCollectionTitleRegex().Match(html);
        if (titleMatch.Success)
        {
            collectionTitle = WebUtility.HtmlDecode(titleMatch.Groups[1].Value).Trim();
        }
        else
        {
            var pageTitleMatch = HtmlPageTitleRegex().Match(html);
            if (pageTitleMatch.Success)
            {
                collectionTitle = WebUtility.HtmlDecode(pageTitleMatch.Groups[1].Value)
                    .Replace("Steam Workshop::", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Trim();
            }
        }

        var ids = new List<string>();
        var itemTitles = new Dictionary<string, string>(StringComparer.Ordinal);
        var matches = HtmlSharedFileRegex().Matches(html);

        for (int i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            var id = match.Groups[1].Value;
            if (!ids.Contains(id, StringComparer.Ordinal))
            {
                ids.Add(id);
            }

            if (!itemTitles.ContainsKey(id))
            {
                var searchStart = match.Index;
                var nextMatchIndex = i + 1 < matches.Count ? matches[i + 1].Index : html.Length;
                var searchLen = Math.Min(1800, Math.Max(0, nextMatchIndex - searchStart));
                if (searchLen > 0)
                {
                    var slice = html.Substring(searchStart, searchLen);
                    var itemTitleMatch = HtmlItemTitleRegex().Match(slice);
                    if (itemTitleMatch.Success)
                    {
                        var decoded = WebUtility.HtmlDecode(itemTitleMatch.Groups[1].Value).Trim();
                        if (!string.IsNullOrWhiteSpace(decoded))
                        {
                            itemTitles[id] = decoded;
                        }
                    }
                }
            }
        }

        return (collectionTitle, ids, itemTitles);
    }

    private static async Task<Dictionary<string, (string Title, long FileSize)>> FetchFileDetailsBatchAsync(
        IReadOnlyList<string> ids,
        CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>(ids.Count + 1)
        {
            new("itemcount", ids.Count.ToString())
        };

        for (int i = 0; i < ids.Count; i++)
        {
            form.Add(new($"publishedfileids[{i}]", ids[i]));
        }

        using var content = new FormUrlEncodedContent(form);
        using var response = await Http.PostAsync(FileDetailsUrl, content, ct);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var result = new Dictionary<string, (string Title, long FileSize)>(StringComparer.Ordinal);
        if (!doc.RootElement.TryGetProperty("response", out var respEl) ||
            !respEl.TryGetProperty("publishedfiledetails", out var details) ||
            details.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in details.EnumerateArray())
        {
            if (!item.TryGetProperty("publishedfileid", out var idEl))
                continue;

            var id = (idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : idEl.GetRawText())?.Trim().Trim('"');
            if (string.IsNullOrEmpty(id))
                continue;

            var title = item.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String
                ? (titleEl.GetString() ?? string.Empty).Trim()
                : string.Empty;

            long size = 0;
            if (item.TryGetProperty("file_size", out var sizeEl))
            {
                if (sizeEl.ValueKind == JsonValueKind.Number && sizeEl.TryGetInt64(out var numericSize))
                {
                    size = numericSize;
                }
                else if (sizeEl.ValueKind == JsonValueKind.String && long.TryParse(sizeEl.GetString(), out var parsedSize))
                {
                    size = parsedSize;
                }
            }

            result[id] = (title, size);
        }

        return result;
    }

    private static string GetMenuDirectory(string gmodPath) =>
        Path.Combine(gmodPath.Trim(), "garrysmod", "lua", "menu");

    private static string? RemoveMarkedBlock(string content)
    {
        var startIdx = content.IndexOf(StartMarker, StringComparison.Ordinal);
        if (startIdx < 0)
            return null;

        var endIdx = content.IndexOf(EndMarker, startIdx, StringComparison.Ordinal);
        if (endIdx < 0)
            return null;

        endIdx += EndMarker.Length;
        var before = content[..startIdx].TrimEnd('\r', '\n');
        var after = content[endIdx..].TrimStart('\r', '\n');

        return string.IsNullOrEmpty(after)
            ? before + "\n"
            : before + "\n" + after;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TruthBulletLauncher/1.0");
        return client;
    }

    [GeneratedRegex(@"^\d{5,15}$")]
    private static partial Regex PureIdRegex();

    [GeneratedRegex(@"(?:[?&]id=|CommunityFilePage/)(\d{5,15})", RegexOptions.IgnoreCase)]
    private static partial Regex CollectionUrlIdRegex();

    [GeneratedRegex(@"(?:^|_)(\d{5,15})\.gma$", RegexOptions.IgnoreCase)]
    private static partial Regex AddonGmaIdRegex();

    [GeneratedRegex(@"^(\d{5,15})\.(?:gma|cache)$", RegexOptions.IgnoreCase)]
    private static partial Regex CacheWorkshopIdRegex();

    [GeneratedRegex(@"<div[^>]*class=""[^""]*workshopItemTitle[^""]*""[^>]*>\s*([^<]+?)\s*</div>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlCollectionTitleRegex();

    [GeneratedRegex(@"<title>\s*([^<]+?)\s*</title>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlPageTitleRegex();

    [GeneratedRegex(@"id=""sharedfile_(\d{5,15})""", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlSharedFileRegex();

    [GeneratedRegex(@"class=""[^""]*workshopItemTitle[^""]*""[^>]*>\s*([^<]+?)\s*<", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlItemTitleRegex();
}
