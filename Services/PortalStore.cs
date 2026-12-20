using System.Net.Http.Json;
using System.Text.Json;
using CrewHop.Portal.Models;
using Microsoft.JSInterop;

namespace CrewHop.Portal.Services;

/// <summary>
/// In-browser portal state: loads seed JSON once, then persists edits in localStorage.
/// No backend — suitable for the prototype / school demonstration.
/// </summary>
public sealed class PortalStore
{
    // Bump the key when seed shape changes so browsers pick up the new Aarhus demo data.
    private const string StorageKey = "crewhop.portal.data.v3";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly HttpClient _http;
    private readonly IJSRuntime _js;
    private PortalData _data = new();
    private bool _loaded;

    public PortalStore(HttpClient http, IJSRuntime js)
    {
        _http = http;
        _js = js;
    }

    public event Action? Changed;

    public BusinessProfile Business => _data.Business;
    public IReadOnlyList<Venue> Venues => _data.Venues;
    public IReadOnlyList<Promotion> Promotions => _data.Promotions;
    public IReadOnlyList<Campaign> Campaigns => _data.Campaigns;

    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }

        try
        {
            var raw = await _js.InvokeAsync<string?>("crewhopStorage.get", StorageKey);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parsed = JsonSerializer.Deserialize<PortalData>(raw, JsonOptions);
                if (parsed is not null)
                {
                    _data = parsed;
                    var changed = EnsureDemoBusiness()
                                  | EnsureVenueImages()
                                  | EnsureSignaturePromos()
                                  | EnsureVenueOfferConsistency()
                                  | SyncStatusesFromDates();
                    if (changed)
                    {
                        await PersistAsync();
                    }

                    _loaded = true;
                    return;
                }
            }
        }
        catch
        {
            // Fall through to seed.
        }

        var seed = await _http.GetFromJsonAsync<PortalData>("data/seed.json", JsonOptions)
                   ?? throw new InvalidOperationException("Could not load portal data.");
        _data = seed;
        EnsureDemoBusiness();
        EnsureVenueImages();
        EnsureSignaturePromos();
        EnsureVenueOfferConsistency();
        SyncStatusesFromDates();
        _loaded = true;
        await PersistAsync();
    }

    /// <summary>
    /// Derive Running / Scheduled / Ended from the calendar.
    /// Manual "Paused" is kept until the end date passes.
    /// </summary>
    public static string StatusFromDates(DateOnly start, DateOnly end, string? current = null)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (today < start)
        {
            return "Scheduled";
        }

        if (today > end)
        {
            return "Ended";
        }

        if (string.Equals(current, "Paused", StringComparison.OrdinalIgnoreCase))
        {
            return "Paused";
        }

        return "Running";
    }

    private bool SyncStatusesFromDates()
    {
        var changed = false;
        foreach (var promo in _data.Promotions)
        {
            var next = StatusFromDates(promo.StartDate, promo.EndDate, promo.Status);
            if (!string.Equals(promo.Status, next, StringComparison.Ordinal))
            {
                promo.Status = next;
                changed = true;
            }
        }

        foreach (var campaign in _data.Campaigns)
        {
            var next = StatusFromDates(campaign.StartDate, campaign.EndDate, campaign.Status);
            if (!string.Equals(campaign.Status, next, StringComparison.Ordinal))
            {
                campaign.Status = next;
                changed = true;
            }
        }

        return changed;
    }

    private bool EnsureDemoBusiness()
    {
        var changed = false;
        if (_data.Business.ContactEmail != "demo@crewhop.com")
        {
            _data.Business.ContactEmail = "demo@crewhop.com";
            changed = true;
        }

        if (_data.Business.OwnerName != "Demo User")
        {
            _data.Business.OwnerName = "Demo User";
            changed = true;
        }

        return changed;
    }

    private static readonly Dictionary<string, string> DefaultVenueImages = new()
    {
        ["venue-oak-room"] = "images/venues/cafe.jpg",
        ["venue-blue-harbor"] = "images/venues/barbershop.jpg",
        ["venue-nightingale"] = "images/venues/bar.jpg",
        ["venue-riverside"] = "images/venues/terrace.jpg"
    };

    private bool EnsureVenueImages()
    {
        var changed = false;
        var blue = _data.Venues.FirstOrDefault(v => v.Id == "venue-blue-harbor");
        if (blue is not null
            && (blue.Name.Contains("Café", StringComparison.OrdinalIgnoreCase)
                || blue.Category.Equals("Café", StringComparison.OrdinalIgnoreCase)))
        {
            blue.Name = "Blue Harbor Barber";
            blue.Category = "Barbershop";
            changed = true;
        }

        foreach (var venue in _data.Venues)
        {
            if (venue.ImageUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fallback = DefaultVenueImages.TryGetValue(venue.Id, out var path)
                ? path
                : "images/venues/cafe.jpg";

            if (string.IsNullOrWhiteSpace(venue.ImageUrl)
                || venue.ImageUrl.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                || (venue.ImageUrl.StartsWith("images/venues/", StringComparison.OrdinalIgnoreCase)
                    && !venue.ImageUrl.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)))
            {
                venue.ImageUrl = fallback;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Venue deletion is disabled for demos (agreed with stakeholders).</summary>
    public bool CanRemoveVenue(string id) => false;

    public bool CanRemovePromotion(Promotion promo) =>
        promo.Views <= 0 && promo.Redemptions <= 0;

    public bool CanRemoveCampaign(Campaign campaign) =>
        campaign.Impressions <= 0 && campaign.Clicks <= 0 && campaign.Bookings <= 0;

    private bool EnsureSignaturePromos()
    {
        var changed = false;
        var potato = _data.Promotions.FirstOrDefault(p =>
            p.Title.Equals("Potato", StringComparison.OrdinalIgnoreCase)
            || p.Id == "promo-potato");

        if (potato is not null)
        {
            potato.Id = "promo-student-night";
            potato.VenueId = "venue-nightingale";
            potato.Title = "Student Night";
            potato.Description = "Show a student ID after 8pm for a free soft drink with any cocktail.";
            potato.DiscountLabel = "Free drink";
            potato.Status = "Running";
            if (potato.Views <= 0)
            {
                potato.Views = 2840;
                potato.Redemptions = 317;
                potato.Spend = 650;
            }

            changed = true;
        }
        else if (!_data.Promotions.Any(p => p.Id == "promo-student-night"
                                           || p.Title.Equals("Student Night", StringComparison.OrdinalIgnoreCase)))
        {
            _data.Promotions.Insert(0, new Promotion
            {
                Id = "promo-student-night",
                VenueId = "venue-nightingale",
                Title = "Student Night",
                Description = "Show a student ID after 8pm for a free soft drink with any cocktail.",
                Status = "Running",
                StartDate = new DateOnly(2026, 11, 21),
                EndDate = new DateOnly(2026, 12, 31),
                DiscountLabel = "Free drink",
                Views = 2840,
                Redemptions = 317,
                Spend = 650
            });
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Keep barbershop offers haircut-related (no brunch/pastry/lunch leftovers).
    /// </summary>
    private bool EnsureVenueOfferConsistency()
    {
        var changed = false;
        foreach (var promo in _data.Promotions.Where(p => p.VenueId == "venue-blue-harbor").ToList())
        {
            var foodLike = ContainsAny(promo.Title, "brunch", "pastry", "lunch", "menu")
                           || ContainsAny(promo.Description, "brunch", "pastry", "lunch", "plate");
            if (!foodLike && promo.Id != "promo-brunch")
            {
                continue;
            }

            promo.Id = "promo-fade-friday";
            promo.Title = "Fade Friday";
            promo.Description = "15% off skin fades and beard tidy-ups every Friday afternoon.";
            promo.DiscountLabel = "15% off";
            promo.StartDate = new DateOnly(2026, 12, 1);
            promo.EndDate = new DateOnly(2027, 1, 31);
            if (promo.Views <= 0)
            {
                promo.Views = 2180;
                promo.Redemptions = 264;
            }

            if (promo.Spend > 0 && promo.Spend < 200)
            {
                promo.Spend *= 7.5; // legacy EUR → DKK scale for old localStorage
            }
            else if (promo.Spend <= 0)
            {
                promo.Spend = 700;
            }

            changed = true;
        }

        var lunchCamp = _data.Campaigns.FirstOrDefault(c =>
            c.Id == "camp-harbor-lunch"
            || (c.VenueId == "venue-blue-harbor"
                && ContainsAny(c.Name, "lunch", "brunch", "pastry")));
        if (lunchCamp is not null)
        {
            lunchCamp.Id = "camp-harbor-cuts";
            lunchCamp.Name = "Blue Harbor Student Cuts";
            lunchCamp.Objective = "Increase foot traffic";
            lunchCamp.Audience = "University students";
            lunchCamp.StartDate = new DateOnly(2026, 12, 1);
            lunchCamp.EndDate = new DateOnly(2026, 12, 31);
            if (lunchCamp.Budget > 0 && lunchCamp.Budget < 500)
            {
                lunchCamp.Budget = Math.Round(lunchCamp.Budget * 7.5m, 0);
            }
            else if (lunchCamp.Budget < 500)
            {
                lunchCamp.Budget = 2100;
            }

            changed = true;
        }

        return changed;
    }

    private static bool ContainsAny(string? text, params string[] needles) =>
        !string.IsNullOrWhiteSpace(text)
        && needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    public async Task UpdateVenueImageAsync(string id, string imageUrl)
    {
        var venue = _data.Venues.FirstOrDefault(v => v.Id == id);
        if (venue is null || string.IsNullOrWhiteSpace(imageUrl))
        {
            return;
        }

        venue.ImageUrl = imageUrl;
        await PersistAsync();
        Changed?.Invoke();
    }

    public Venue? GetVenue(string id) => _data.Venues.FirstOrDefault(v => v.Id == id);

    public IEnumerable<Promotion> PromotionsForVenue(string venueId) =>
        _data.Promotions.Where(p => p.VenueId == venueId);

    public IEnumerable<Campaign> CampaignsForVenue(string venueId) =>
        _data.Campaigns.Where(c => c.VenueId == venueId);

    public async Task AddPromotionAsync(CreatePromotionRequest request)
    {
        var promo = new Promotion
        {
            Id = $"promo-{Guid.NewGuid():N}"[..13],
            VenueId = request.VenueId,
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            DiscountLabel = request.DiscountLabel.Trim(),
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            Status = StatusFromDates(request.StartDate, request.EndDate),
            Views = 0,
            Redemptions = 0,
            Spend = 0
        };

        _data.Promotions.Insert(0, promo);
        await PersistAsync();
        Changed?.Invoke();
    }

    public async Task AddCampaignAsync(CreateCampaignRequest request)
    {
        var campaign = new Campaign
        {
            Id = $"camp-{Guid.NewGuid():N}"[..12],
            VenueId = request.VenueId,
            Name = request.Name.Trim(),
            Objective = request.Objective.Trim(),
            Audience = request.Audience.Trim(),
            Budget = request.Budget,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            Status = StatusFromDates(request.StartDate, request.EndDate),
            Impressions = 0,
            Clicks = 0,
            Bookings = 0
        };

        _data.Campaigns.Insert(0, campaign);
        await PersistAsync();
        Changed?.Invoke();
    }

    public async Task SetPromotionStatusAsync(string id, string status)
    {
        var promo = _data.Promotions.FirstOrDefault(p => p.Id == id);
        if (promo is null)
        {
            return;
        }

        promo.Status = status;
        await PersistAsync();
        Changed?.Invoke();
    }

    public async Task RemovePromotionAsync(string id)
    {
        var promo = _data.Promotions.FirstOrDefault(p => p.Id == id);
        if (promo is null || !CanRemovePromotion(promo))
        {
            return;
        }

        _data.Promotions.RemoveAll(p => p.Id == id);
        await PersistAsync();
        Changed?.Invoke();
    }

    public async Task SetCampaignStatusAsync(string id, string status)
    {
        var campaign = _data.Campaigns.FirstOrDefault(c => c.Id == id);
        if (campaign is null)
        {
            return;
        }

        campaign.Status = status;
        await PersistAsync();
        Changed?.Invoke();
    }

    public async Task RemoveCampaignAsync(string id)
    {
        var campaign = _data.Campaigns.FirstOrDefault(c => c.Id == id);
        if (campaign is null || !CanRemoveCampaign(campaign))
        {
            return;
        }

        _data.Campaigns.RemoveAll(c => c.Id == id);
        await PersistAsync();
        Changed?.Invoke();
    }

    public async Task SetVenueStatusAsync(string id, string status)
    {
        var venue = _data.Venues.FirstOrDefault(v => v.Id == id);
        if (venue is null)
        {
            return;
        }

        venue.Status = status;
        await PersistAsync();
        Changed?.Invoke();
    }

    public Task RemoveVenueAsync(string id) => Task.CompletedTask;

    private async Task PersistAsync()
    {
        var json = JsonSerializer.Serialize(_data, JsonOptions);
        await _js.InvokeVoidAsync("crewhopStorage.set", StorageKey, json);
    }
}
