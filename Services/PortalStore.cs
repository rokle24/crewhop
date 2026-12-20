using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrewHop.Portal.Models;
using Microsoft.JSInterop;

namespace CrewHop.Portal.Services;

/// <summary>Shared state for the demo business, independent of the operator's login session.</summary>
public sealed class PortalStore
{
    private const string StorageKey = "crewhop.portal.data.v3";
    private const int SchemaVersion = 2;
    private const string SaveError = "Changes could not be saved. Check browser storage space and permissions. If another tab changed this portal, reload before trying again.";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        // Reading an unknown format and writing it back would silently drop fields.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly HttpClient _http;
    private readonly IJSRuntime _js;
    private PortalData _data = new();
    private Task? _loading;
    private string? _snapshot;
    private bool _saving;
    private DateTime _lastCheck = DateTime.Today;

    public PortalStore(HttpClient http, IJSRuntime js)
    {
        _http = http;
        _js = js;
    }

    public event Action? Changed;
    public string? Error { get; private set; }

    public BusinessProfile Business => _data.Business;
    public IReadOnlyList<Venue> Venues => _data.Venues;
    public IReadOnlyList<Promotion> Promotions => _data.Promotions;
    public IReadOnlyList<Campaign> Campaigns => _data.Campaigns;

    // The layout and the current page can request data at the same time.
    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        try
        {
            // Only a missing key is a new installation. Unreadable data must never be reseeded.
            var raw = await _js.InvokeAsync<string?>("crewhopStorage.get", StorageKey);
            var data = raw is null
                ? await _http.GetFromJsonAsync<PortalData>("data/seed.json", JsonOptions)
                : JsonSerializer.Deserialize<PortalData>(raw, JsonOptions);

            if (data is null)
            {
                throw new JsonException();
            }

            var migrated = PrepareData(data);
            SyncStatuses(data);
            _data = data;
            _snapshot = JsonSerializer.Serialize(data, JsonOptions);
            if (raw is null || migrated)
            {
                await _js.InvokeVoidAsync("crewhopStorage.set", StorageKey, _snapshot);
            }
        }
        catch (JSException)
        {
            Error = _snapshot is null
                ? "Cannot access browser storage. Check site permissions and reload. No data has been replaced."
                : SaveError;
        }
        catch (JsonException)
        {
            Error = "Portal data could not be read. Your saved data has been left untouched. Check the stored data and reload.";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // A timed-out first visit can be retried without creating an empty dataset.
            Error = "Could not load the sample data. Check your connection and reload.";
        }
    }

    private static bool PrepareData(PortalData data)
    {
        if (data.Business is null || data.Venues is null || data.Promotions is null || data.Campaigns is null
            || data.SchemaVersion is < 0 or > SchemaVersion)
        {
            throw new JsonException();
        }

        var legacy = data.SchemaVersion == 0;
        var venueIds = new HashSet<string>();
        foreach (var venue in data.Venues)
        {
            // Venue IDs are referenced by both collections, so ambiguous links cannot be repaired safely.
            if (venue is null || string.IsNullOrWhiteSpace(venue.Id) || !venueIds.Add(venue.Id)
                || string.IsNullOrWhiteSpace(venue.Status))
            {
                throw new JsonException();
            }

            if (legacy)
            {
                // The old pause action lost the original status of the demo's seasonal venue.
                venue.IsSeasonal = venue.Status == "Seasonal" || venue.Id == "venue-riverside";
                if (venue.IsSeasonal && venue.Status == "Active")
                {
                    venue.Status = "Seasonal";
                }
            }
        }

        // Match before duplicate repair can change a sample ID. Run once so later date edits stick.
        var extended = data.SchemaVersion < 2 && ExtendOriginalSamples(data);
        var repairedPromotions = PrepareOffers(data.Promotions, "promo", legacy);
        var repairedCampaigns = PrepareOffers(data.Campaigns, "camp", legacy);
        data.SchemaVersion = SchemaVersion;
        return legacy || repairedPromotions || repairedCampaigns || extended;
    }

    private static bool ExtendOriginalSamples(PortalData data)
    {
        if (data.Business.Id != "biz-harbor-vine") return false;

        var changed = false;
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var offer in data.Promotions.Cast<ScheduledOffer>().Concat(data.Campaigns))
        {
            if (offer is null || offer.ManualStatus is not null) continue;

            // Version 1 recorded manual stops separately. Older ended records are ambiguous.
            var expiredByDate = data.SchemaVersion == 1 && offer.Status == "Ended" && offer.EndDate < today;
            if (offer.Status is not ("Running" or "Scheduled") && !expiredByDate) continue;

            // An edited sample keeps its ID. Match the full original record before changing its end date.
            var originalEnd = offer.Id == "camp-night-weekend" ? new DateOnly(2026, 12, 20) : new DateOnly(2026, 12, 31);
            if (offer.EndDate != originalEnd || !MatchesOriginalSample(offer)) continue;

            offer.EndDate = new DateOnly(2027, 1, 31);
            changed = true;
        }

        return changed;
    }

    private static bool MatchesOriginalSample(ScheduledOffer offer) => offer switch
    {
        Promotion
        {
            Id: "promo-student-night", VenueId: "venue-nightingale", Title: "Student Night",
            Description: "Show a student ID after 8pm for a free soft drink with any cocktail.",
            DiscountLabel: "Free drink", Views: 2840, Redemptions: 317, Spend: 650
        } => offer.StartDate == new DateOnly(2026, 11, 21),
        Promotion
        {
            Id: "promo-chef-table", VenueId: "venue-oak-room", Title: "Chef’s Table Tuesday",
            Description: "20% off the tasting menu for parties of two or more on Tuesdays.",
            DiscountLabel: "20% off", Views: 2140, Redemptions: 168, Spend: 1050
        } => offer.StartDate == new DateOnly(2026, 11, 10),
        Campaign
        {
            Id: "camp-harbor-cuts", VenueId: "venue-blue-harbor", Name: "Blue Harbor Student Cuts",
            Objective: "Increase foot traffic", Audience: "University students", Budget: 2100,
            Impressions: 8600, Clicks: 410, Bookings: 58
        } => offer.StartDate == new DateOnly(2026, 12, 1),
        Campaign
        {
            Id: "camp-night-weekend", VenueId: "venue-nightingale", Name: "Weekend Lounge Push",
            Objective: "Drive reservations", Audience: "Nightlife seekers 25–40", Budget: 3900,
            Impressions: 4200, Clicks: 186, Bookings: 22
        } => offer.StartDate == new DateOnly(2026, 12, 5),
        _ => false
    };

    private static bool PrepareOffers(IEnumerable<ScheduledOffer> offers, string prefix, bool legacy)
    {
        var repaired = false;
        var ids = new HashSet<string>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var offer in offers)
        {
            if (offer is null || offer.ManualStatus is not (null or "Ended" or "Paused"))
            {
                throw new JsonException();
            }

            // Legacy keyword replacement could give several records the same demo ID.
            // Keep every record and only re-key collisions, without guessing at lost text or DKK amounts.
            if (string.IsNullOrWhiteSpace(offer.Id) || !ids.Add(offer.Id))
            {
                offer.Id = $"{prefix}-{Guid.NewGuid():N}";
                ids.Add(offer.Id);
                repaired = true;
            }

            // With no override field, an early end can only have come from a stop action.
            if (legacy && (offer.Status == "Paused" || (offer.Status == "Ended" && offer.EndDate >= today)))
            {
                offer.ManualStatus ??= offer.Status;
            }
        }

        return repaired;
    }

    /// <summary>Both dates are inclusive. Expiry wins over a pause, and edits never clear a stop.</summary>
    public static string StatusFromDates(DateOnly start, DateOnly end, string? current = null)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (start == default || end < start || today > end || current == "Ended")
        {
            return "Ended";
        }

        if (current == "Paused")
        {
            return "Paused";
        }

        return today < start ? "Scheduled" : "Running";
    }

    public void RefreshStatuses()
    {
        // Even an already stopped offer loses its Restart button when its dates expire.
        var today = DateTime.Today;
        if (SyncStatuses(_data) || _lastCheck != today)
        {
            _lastCheck = today;
            Changed?.Invoke();
        }
    }

    private static bool SyncStatuses(PortalData data)
    {
        var changed = false;
        foreach (var offer in data.Promotions.Cast<ScheduledOffer>().Concat(data.Campaigns))
        {
            var next = StatusFromDates(offer.StartDate, offer.EndDate, offer.ManualStatus);
            if (next != offer.Status)
            {
                offer.Status = next;
                changed = true;
            }
        }

        return changed;
    }

    public Venue? GetVenue(string id) => Venues.FirstOrDefault(v => v.Id == id);

    public IEnumerable<Promotion> PromotionsForVenue(string venueId) =>
        Promotions.Where(p => p.VenueId == venueId);

    public IEnumerable<Campaign> CampaignsForVenue(string venueId) =>
        Campaigns.Where(c => c.VenueId == venueId);

    // Venues can only be paused. Offers can be removed until they have a history.
    public bool CanRemovePromotion(Promotion promo) =>
        promo.Views <= 0 && promo.Redemptions <= 0 && promo.Spend <= 0;

    public bool CanRemoveCampaign(Campaign campaign) =>
        campaign.Impressions <= 0 && campaign.Clicks <= 0 && campaign.Bookings <= 0;

    public Task UpdateVenueImageAsync(string id, string imageUrl) => SaveAsync(data =>
    {
        var venue = FindVenue(data, id);
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            throw new InvalidOperationException("Choose a valid venue photo.");
        }

        venue.ImageUrl = imageUrl;
    });

    public Task SetVenueStatusAsync(string id, string status) => SaveAsync(data =>
    {
        var venue = FindVenue(data, id);
        venue.Status = status switch
        {
            "Paused" => "Paused",
            "Active" => venue.IsSeasonal ? "Seasonal" : "Active",
            _ => throw new InvalidOperationException("Choose a valid venue status.")
        };
    });

    public Task AddPromotionAsync(CreatePromotionRequest request) => SaveAsync(data =>
    {
        var promo = new Promotion { Id = $"promo-{Guid.NewGuid():N}" };
        ApplyPromotion(data, promo, request);
        data.Promotions.Insert(0, promo);
    });

    public Task UpdatePromotionAsync(string id, CreatePromotionRequest request) =>
        SaveAsync(data => ApplyPromotion(data, FindPromotion(data, id), request));

    private static void ApplyPromotion(PortalData data, Promotion promo, CreatePromotionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.DiscountLabel))
        {
            throw new InvalidOperationException("Enter a promotion title and discount label.");
        }

        ApplySchedule(data, promo, request.VenueId, request.StartDate, request.EndDate);
        promo.Title = request.Title.Trim();
        promo.Description = request.Description?.Trim() ?? "";
        promo.DiscountLabel = request.DiscountLabel.Trim();
    }

    public Task AddCampaignAsync(CreateCampaignRequest request) => SaveAsync(data =>
    {
        var campaign = new Campaign { Id = $"camp-{Guid.NewGuid():N}" };
        ApplyCampaign(data, campaign, request);
        data.Campaigns.Insert(0, campaign);
    });

    public Task UpdateCampaignAsync(string id, CreateCampaignRequest request) =>
        SaveAsync(data => ApplyCampaign(data, FindCampaign(data, id), request));

    private static void ApplyCampaign(PortalData data, Campaign campaign, CreateCampaignRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new InvalidOperationException("Enter a campaign name.");
        }

        if (string.IsNullOrWhiteSpace(request.Objective) || string.IsNullOrWhiteSpace(request.Audience))
        {
            throw new InvalidOperationException("Choose a campaign objective and audience.");
        }

        if (request.Budget <= 0 || decimal.Round(request.Budget, 2) != request.Budget)
        {
            throw new InvalidOperationException("Enter a positive DKK budget with at most two decimal places.");
        }

        ApplySchedule(data, campaign, request.VenueId, request.StartDate, request.EndDate);
        campaign.Name = request.Name.Trim();
        campaign.Objective = request.Objective.Trim();
        campaign.Audience = request.Audience.Trim();
        campaign.Budget = request.Budget;
    }

    // Create and edit share the same validation. Edits leave IDs, metrics and overrides intact.
    private static void ApplySchedule(PortalData data, ScheduledOffer offer, string venueId, DateOnly start, DateOnly end)
    {
        var venue = FindVenue(data, venueId);
        if (start == default || end == default || end < start)
        {
            throw new InvalidOperationException("Enter both dates. The end date must be on or after the start date.");
        }

        offer.VenueId = venue.Id;
        offer.StartDate = start;
        offer.EndDate = end;
    }

    public Task SetPromotionStatusAsync(string id, string status) =>
        SaveAsync(data => SetManualStatus(FindPromotion(data, id), status));

    public Task SetCampaignStatusAsync(string id, string status) =>
        SaveAsync(data => SetManualStatus(FindCampaign(data, id), status));

    private static void SetManualStatus(ScheduledOffer offer, string status)
    {
        if (StatusFromDates(offer.StartDate, offer.EndDate) == "Ended")
        {
            throw new InvalidOperationException("Edit the dates before changing the status of an expired offer.");
        }

        offer.ManualStatus = status switch
        {
            "Paused" => "Paused",
            "Ended" => "Ended",
            // Resume returns control to the dates, so a future start remains scheduled.
            "Running" => null,
            _ => throw new InvalidOperationException("Choose a valid status.")
        };
    }

    public Task RemovePromotionAsync(string id) => SaveAsync(data =>
    {
        var promo = FindPromotion(data, id);
        if (!CanRemovePromotion(promo))
        {
            throw new InvalidOperationException("Promotions with recorded activity cannot be removed.");
        }

        data.Promotions.Remove(promo);
    });

    public Task RemoveCampaignAsync(string id) => SaveAsync(data =>
    {
        var campaign = FindCampaign(data, id);
        if (!CanRemoveCampaign(campaign))
        {
            throw new InvalidOperationException("Campaigns with recorded activity cannot be removed.");
        }

        data.Campaigns.Remove(campaign);
    });

    private static Venue FindVenue(PortalData data, string id) =>
        data.Venues.FirstOrDefault(v => v.Id == id) ?? throw new InvalidOperationException("Select a valid venue.");

    private static Promotion FindPromotion(PortalData data, string id) =>
        data.Promotions.FirstOrDefault(p => p.Id == id) ?? throw new InvalidOperationException("This promotion no longer exists.");

    private static Campaign FindCampaign(PortalData data, string id) =>
        data.Campaigns.FirstOrDefault(c => c.Id == id) ?? throw new InvalidOperationException("This campaign no longer exists.");

    private async Task SaveAsync(Action<PortalData> change)
    {
        await EnsureLoadedAsync();
        if (_snapshot is null)
        {
            throw new InvalidOperationException(Error ?? "Cannot save until portal data loads. Reload and try again.");
        }

        if (_saving)
        {
            throw new InvalidOperationException("Please wait for the previous change to finish saving.");
        }

        // Work on a copy of this small prototype dataset. No component sees the change
        // until storage accepts it, even if a large photo exhausts the browser quota.
        var next = JsonSerializer.Deserialize<PortalData>(_snapshot, JsonOptions)!;
        change(next);
        SyncStatuses(next);
        var json = JsonSerializer.Serialize(next, JsonOptions);
        _saving = true;
        try
        {
            await _js.InvokeVoidAsync("crewhopStorage.set", StorageKey, json);
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException(SaveError, ex);
        }
        finally
        {
            _saving = false;
        }

        _data = next;
        _snapshot = json;
        Error = null;
        Changed?.Invoke();
    }
}
