using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.JellyCAP.Configuration;
using Jellyfin.Plugin.JellyCAP.Models;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.JellyCAP.Services;

/// <summary>
/// Discovers collections and builds provider-safe context from their linked members.
/// </summary>
public sealed class CollectionContextService
{
    private const int MaximumContextCharacters = 200_000;

    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="CollectionContextService"/> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin library manager.</param>
    public CollectionContextService(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Lists collections by name.
    /// </summary>
    /// <param name="search">Optional case-insensitive name filter.</param>
    /// <param name="trackingFilter">Optional durable activity filter.</param>
    /// <param name="activity">Durable generation activity indexed by collection identifier.</param>
    /// <param name="sortOrder">Collection name ordering.</param>
    /// <param name="startIndex">Zero-based index of the first result.</param>
    /// <param name="limit">Maximum number of results to return.</param>
    /// <param name="artworkFilter">Optional missing-artwork filter.</param>
    /// <param name="metadataFilter">Optional missing-metadata filter.</param>
    /// <returns>A bounded page of matching collections.</returns>
    public PagedResult<CollectionSummary> ListCollections(
        string? search,
        CollectionTrackingFilter trackingFilter,
        IReadOnlyDictionary<Guid, CollectionGenerationActivity> activity,
        CollectionSortOrder sortOrder,
        int startIndex,
        int limit,
        string? artworkFilter = null,
        string? metadataFilter = null)
    {
        var configuration = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var (filtered, artworkById) = FilterCollections(search, trackingFilter, activity, artworkFilter, metadataFilter, configuration);
        var matching = (sortOrder == CollectionSortOrder.NameDescending
                ? filtered.OrderByDescending(boxSet => boxSet.Name, StringComparer.OrdinalIgnoreCase)
                : filtered.OrderBy(boxSet => boxSet.Name, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        var boundedStartIndex = Math.Max(0, startIndex);
        var boundedLimit = Math.Clamp(limit, 1, 100);

        var items = matching
            .Skip(boundedStartIndex)
            .Take(boundedLimit)
            .Select(boxSet => new CollectionSummary
            {
                Id = boxSet.Id,
                Name = boxSet.Name ?? string.Empty,
                SortTitle = boxSet.ForcedSortName ?? string.Empty,
                ContentRating = boxSet.OfficialRating ?? string.Empty,
                CommunityRating = boxSet.CommunityRating,
                ProductionYear = boxSet.ProductionYear,
                PremiereDate = NormalizeDate(boxSet.PremiereDate),
                Overview = boxSet.Overview ?? string.Empty,
                Genres = Normalize(boxSet.Genres),
                Tags = Normalize(boxSet.Tags),
                LinkedItemCount = boxSet.LinkedChildren.Length,
                Activity = activity.GetValueOrDefault(boxSet.Id)
                    ?? new CollectionGenerationActivity { CollectionId = boxSet.Id }
            })
            .ToArray();

        if (configuration.MonitoredArtworkTypes is { Length: > 0 })
        {
            artworkById ??= GetArtworkById(items.Select(item => item.Id));
            foreach (var item in items)
            {
                item.ArtworkTypes = artworkById.GetValueOrDefault(item.Id);
            }
        }

        return new PagedResult<CollectionSummary>
        {
            Items = items,
            TotalCount = matching.Length,
            StartIndex = boundedStartIndex,
            PageSize = boundedLimit
        };
    }

    /// <summary>
    /// Gets all collection identifiers matching the dashboard filters.
    /// </summary>
    public Guid[] ListCollectionIds(
        string? search,
        CollectionTrackingFilter trackingFilter,
        IReadOnlyDictionary<Guid, CollectionGenerationActivity> activity,
        string? artworkFilter = null,
        string? metadataFilter = null)
    {
        var configuration = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var (collections, _) = FilterCollections(search, trackingFilter, activity, artworkFilter, metadataFilter, configuration);
        return collections
            .OrderBy(boxSet => boxSet.SortName, StringComparer.OrdinalIgnoreCase)
            .Select(boxSet => boxSet.Id)
            .ToArray();
    }

    private (IEnumerable<BoxSet> Collections, Dictionary<Guid, string[]>? ArtworkById) FilterCollections(
        string? search,
        CollectionTrackingFilter trackingFilter,
        IReadOnlyDictionary<Guid, CollectionGenerationActivity> activity,
        string? artworkFilter,
        string? metadataFilter,
        PluginConfiguration configuration)
    {
        var candidates = GetCollections()
            .Where(boxSet => string.IsNullOrWhiteSpace(search)
                || (boxSet.Name ?? string.Empty).Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(boxSet => MatchesTrackingFilter(
                activity.GetValueOrDefault(boxSet.Id) ?? new CollectionGenerationActivity { CollectionId = boxSet.Id },
                trackingFilter));
        if (!string.IsNullOrEmpty(metadataFilter))
        {
            candidates = candidates.Where(boxSet => MatchesMissingMetadata(boxSet, metadataFilter, configuration));
        }

        if (string.IsNullOrEmpty(artworkFilter))
        {
            return (candidates, null);
        }

        var monitoredTypes = configuration.MonitoredArtworkTypes ?? [];
        var missingTypes = artworkFilter == "MissingAny"
            ? monitoredTypes
            : monitoredTypes.Where(type => type == artworkFilter).ToArray();
        if (missingTypes.Length == 0)
        {
            // A stale or invalid filter must never expand a bulk queue request.
            return (Array.Empty<BoxSet>(), null);
        }

        var matching = candidates.ToArray();
        var artworkById = GetArtworkById(matching.Select(item => item.Id));
        return (matching.Where(item => artworkById.TryGetValue(item.Id, out var artwork)
            && missingTypes.Any(type => !artwork.Contains(type))), artworkById);
    }

    private static bool MatchesMissingMetadata(BoxSet collection, string filter, PluginConfiguration configuration)
    {
        return filter switch
        {
            "overview" => configuration.GenerateOverview && string.IsNullOrWhiteSpace(collection.Overview),
            "genres" => configuration.GenerateGenres && collection.Genres?.Any(genre => !string.IsNullOrWhiteSpace(genre)) != true,
            "tags" => configuration.GenerateTags && collection.Tags?.Any(tag => !string.IsNullOrWhiteSpace(tag)) != true,
            "sortTitle" => configuration.GenerateSortTitle && string.IsNullOrWhiteSpace(collection.ForcedSortName),
            "contentRating" => configuration.GenerateContentRating && string.IsNullOrWhiteSpace(collection.OfficialRating),
            "communityRating" => configuration.GenerateCommunityRating && !collection.CommunityRating.HasValue,
            "year" => configuration.CalculateReleaseMetadata && !collection.ProductionYear.HasValue,
            "releaseDate" => configuration.CalculateReleaseMetadata && !collection.PremiereDate.HasValue,
            _ => false
        };
    }

    private Dictionary<Guid, string[]> GetArtworkById(IEnumerable<Guid> collectionIds)
    {
        var artwork = new Dictionary<Guid, string[]>();
        foreach (var batch in collectionIds.Chunk(100))
        {
            var options = DtoOptions.StoredColumnsOnly;
            options.EnableImages = true;
            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                ItemIds = batch,
                GroupByPresentationUniqueKey = false,
                DtoOptions = options
            });

            foreach (var item in items)
            {
                artwork[item.Id] = (item.ImageInfos ?? []).Select(image => image.Type.ToString()).Distinct().ToArray();
            }
        }

        return artwork;
    }

    private BoxSet[] GetCollections()
    {
        var query = new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = [BaseItemKind.BoxSet],
            GroupByPresentationUniqueKey = false,
            DtoOptions = DtoOptions.StoredColumnsOnly
        };

        return _libraryManager.GetItemList(query).OfType<BoxSet>().ToArray();
    }

    private static bool MatchesTrackingFilter(
        CollectionGenerationActivity activity,
        CollectionTrackingFilter trackingFilter)
    {
        return trackingFilter switch
        {
            CollectionTrackingFilter.NeverGenerated => activity.GenerationCount == 0,
            CollectionTrackingFilter.Generated => activity.GenerationCount > 0,
            CollectionTrackingFilter.Queued => activity.ActiveJobStatus == GenerationJobStatus.Queued,
            CollectionTrackingFilter.Generating => activity.ActiveJobStatus == GenerationJobStatus.Running,
            CollectionTrackingFilter.Failed => activity.ActiveJobStatus is null
                && activity.LastGenerationSucceeded == false,
            CollectionTrackingFilter.Applied => activity.LastAppliedAtUtc.HasValue,
            CollectionTrackingFilter.NotApplied => !activity.LastAppliedAtUtc.HasValue,
            CollectionTrackingFilter.PendingReview => activity.HasPendingReview,
            CollectionTrackingFilter.NoChanges => activity.ActiveJobStatus is null
                && activity.LastGenerationSucceeded == true
                && activity.LastGenerationHadChanges == false,
            _ => true
        };
    }

    /// <summary>
    /// Gets a collection by identifier.
    /// </summary>
    /// <param name="collectionId">Collection identifier.</param>
    /// <returns>The collection.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when the collection does not exist.</exception>
    public BoxSet GetCollection(Guid collectionId)
    {
        return _libraryManager.GetItemById(collectionId) as BoxSet
            ?? throw new KeyNotFoundException($"Collection '{collectionId}' was not found.");
    }

    /// <summary>
    /// Builds bounded context for generation.
    /// Series are terminal items: their seasons and episodes are never traversed or included.
    /// Nested collections are flattened with a cycle guard.
    /// </summary>
    /// <param name="collectionId">Collection identifier.</param>
    /// <param name="maximumItems">Maximum eligible items to include.</param>
    /// <returns>Sanitized context.</returns>
    public CollectionContext BuildContext(Guid collectionId, int maximumItems)
    {
        var collection = GetCollection(collectionId);
        var eligibleItems = new Dictionary<Guid, BaseItem>();
        AddCollectionItems(collection, eligibleItems, new HashSet<Guid>());

        var ordered = eligibleItems.Values
            .OrderBy(item => item.ProductionYear ?? int.MaxValue)
            .ThenBy(item => item.SortName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var boundedMaximum = Math.Clamp(maximumItems, 1, 1000);
        var communityRatings = ordered
            .Select(item => item.CommunityRating)
            .Where(rating => rating is >= 0 and <= 10)
            .Select(rating => rating!.Value)
            .ToArray();
        var (earliestProductionYear, earliestPremiereDate) = CalculateReleaseMetadata(
            ordered.Select(item => (item.ProductionYear, item.PremiereDate)));
        var boundedItems = BuildBoundedItems(ordered, boundedMaximum);

        return new CollectionContext
        {
            CollectionName = LimitText(collection.Name, 500),
            CurrentSortTitle = LimitText(collection.ForcedSortName, 500),
            CurrentContentRating = LimitText(collection.OfficialRating, 100),
            CurrentCommunityRating = collection.CommunityRating,
            AverageCommunityRating = communityRatings.Length == 0
                ? null
                : (float)Math.Round(communityRatings.Average(), 1, MidpointRounding.AwayFromZero),
            CommunityRatingItemCount = communityRatings.Length,
            CurrentProductionYear = collection.ProductionYear,
            CurrentPremiereDate = NormalizeDate(collection.PremiereDate),
            EarliestProductionYear = earliestProductionYear,
            EarliestPremiereDate = earliestPremiereDate,
            CurrentOverview = LimitText(collection.Overview, 5000),
            CurrentGenres = Normalize(collection.Genres),
            CurrentTags = Normalize(collection.Tags),
            Items = boundedItems,
            OmittedItemCount = Math.Max(0, ordered.Length - boundedItems.Length)
        };
    }

    internal static (int? Year, DateTime? PremiereDate) CalculateReleaseMetadata(
        IEnumerable<(int? ProductionYear, DateTime? PremiereDate)> members)
    {
        int? earliestYear = null;
        DateTime? earliestDate = null;
        foreach (var member in members)
        {
            var date = NormalizeDate(member.PremiereDate);
            var year = member.ProductionYear is >= 1 and <= 9999 ? member.ProductionYear : date?.Year;
            if (!year.HasValue)
            {
                continue;
            }

            if (!earliestYear.HasValue || year.Value < earliestYear.Value)
            {
                earliestYear = year;
                earliestDate = date;
            }
            else if (year == earliestYear && date.HasValue
                && (!earliestDate.HasValue || date.Value < earliestDate.Value))
            {
                earliestDate = date;
            }
        }

        return (earliestYear, earliestDate);
    }

    private static CollectionContextItem[] BuildBoundedItems(
        IEnumerable<BaseItem> orderedItems,
        int maximumItems)
    {
        var result = new List<CollectionContextItem>();
        var characterCount = 0;
        foreach (var item in orderedItems.Take(maximumItems))
        {
            var contextItem = ToContextItem(item);
            var estimatedCharacters = contextItem.Type.Length
                + contextItem.Name.Length
                + contextItem.SortTitle.Length
                + contextItem.ContentRating.Length
                + contextItem.Overview.Length
                + contextItem.Genres.Sum(value => value.Length)
                + contextItem.Tags.Sum(value => value.Length);
            if (result.Count > 0 && characterCount + estimatedCharacters > MaximumContextCharacters)
            {
                break;
            }

            result.Add(contextItem);
            characterCount += estimatedCharacters;
        }

        return result.ToArray();
    }

    private static void AddCollectionItems(
        BoxSet collection,
        IDictionary<Guid, BaseItem> output,
        ISet<Guid> visitedCollections)
    {
        if (!visitedCollections.Add(collection.Id))
        {
            return;
        }

        foreach (var child in collection.GetLinkedChildren(DtoOptions.StoredColumnsOnly))
        {
            switch (child)
            {
                case BoxSet nestedCollection:
                    AddCollectionItems(nestedCollection, output, visitedCollections);
                    break;
                case Episode:
                case Season:
                    // TV context is intentionally series-level. Never send episode or season metadata.
                    break;
                case Series:
                    output.TryAdd(child.Id, child);
                    break;
                default:
                    // Other folders are containers rather than collection content and are skipped.
                    if (!child.IsFolder)
                    {
                        output.TryAdd(child.Id, child);
                    }

                    break;
            }
        }
    }

    private static CollectionContextItem ToContextItem(BaseItem item)
    {
        return new CollectionContextItem
        {
            Type = item.GetBaseItemKind().ToString(),
            Name = LimitText(item.Name, 500),
            SortTitle = LimitText(item.ForcedSortName, 500),
            ContentRating = LimitText(item.OfficialRating, 100),
            CommunityRating = item.CommunityRating,
            Year = item.ProductionYear,
            PremiereDate = NormalizeDate(item.PremiereDate),
            Overview = LimitText(item.Overview, 3000),
            Genres = Normalize(item.Genres),
            Tags = Normalize(item.Tags)
        };
    }

    private static string LimitText(string? value, int maximumLength)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return normalized.Length <= maximumLength
            ? normalized
            : normalized[..maximumLength].TrimEnd();
    }

    private static DateTime? NormalizeDate(DateTime? value)
    {
        return value.HasValue
            ? DateTime.SpecifyKind(value.Value.Date, DateTimeKind.Utc)
            : null;
    }

    private static string[] Normalize(IEnumerable<string>? values)
    {
        return (values ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => LimitText(value, 200))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .Take(100)
            .ToArray();
    }
}
