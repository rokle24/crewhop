using CrewHop.Portal.Services;
using Microsoft.JSInterop;
using Xunit;

namespace CrewHop.Portal.Tests;

public sealed class PortalStoreTests
{
    private const string Barber = "venue-blue-harbor";
    private const string Terrace = "venue-riverside";
    private static readonly HttpClient Http = new();
    private readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    private readonly BrowserStorage _storage = new();

    [Theory]
    [InlineData(0, 0, null, "Running")]
    [InlineData(-1, 0, null, "Running")]
    [InlineData(1, 2, null, "Scheduled")]
    [InlineData(1, 0, null, "Ended")]
    [InlineData(-2, -1, "Paused", "Ended")]
    [InlineData(1, 2, "Paused", "Paused")]
    [InlineData(0, 2, "Ended", "Ended")]
    public void DatesAreInclusiveAndRespectOverrides(int start, int end, string? manual, string expected)
    {
        Assert.Equal(expected, PortalStore.StatusFromDates(_today.AddDays(start), _today.AddDays(end), manual));
    }

    [Fact]
    public async Task LunchtimeHaircutsSurvivesRepeatedLoadsAndStops()
    {
        var store = await OpenAsync();
        await store.AddCampaignAsync(new()
        {
            VenueId = Barber, Name = "Lunchtime Haircuts", Budget = 350m, Audience = "Student groups",
            StartDate = _today, EndDate = _today.AddDays(7)
        });
        var id = Assert.Single(store.Campaigns).Id;
        store = await OpenAsync();
        Assert.Equal("Running", Assert.Single(store.Campaigns).Status);
        await store.SetCampaignStatusAsync(id, "Ended");

        var saved = Assert.Single((await OpenAsync()).Campaigns);
        Assert.Equal((id, Barber, "Lunchtime Haircuts", 350m, "Student groups"),
            (saved.Id, saved.VenueId, saved.Name, saved.Budget, saved.Audience));
        Assert.Equal((_today, _today.AddDays(7), "Ended"), (saved.StartDate, saved.EndDate, saved.Status));
    }

    [Fact]
    public async Task LegacyOverridesAndMetricsSurviveEditingAndResuming()
    {
        _storage.Json = """
            {
              "business": {}, "venues": [{"id":"venue-blue-harbor"}],
              "campaigns": [{"id":"ad","venueId":"venue-blue-harbor","name":"Lunch","status":"Ended",
                "startDate":"2020-01-01","endDate":"2099-01-01","bookings":58,"clicks":80,"impressions":140}],
              "promotions": [{"id":"deal","venueId":"venue-blue-harbor","title":"Brunch","status":"Paused",
                "startDate":"2020-01-01","endDate":"2099-01-01","views":55,"redemptions":22,"spend":350}]
            }
            """;
        var store = await OpenAsync();
        Assert.Equal("Lunch", Assert.Single(store.Campaigns).Name);
        Assert.Equal("Brunch", Assert.Single(store.Promotions).Title);
        await store.UpdateCampaignAsync("ad", new()
        {
            VenueId = Barber, Name = "New cuts", Budget = 425.75m, Audience = "University students",
            Objective = "Increase foot traffic", StartDate = _today, EndDate = _today.AddDays(1)
        });
        await store.UpdatePromotionAsync("deal", new()
        {
            VenueId = Barber, Title = "Lunch cuts", Description = "Choose from the haircut menu",
            DiscountLabel = "10% off", StartDate = _today.AddDays(2), EndDate = _today.AddDays(3)
        });

        store = await OpenAsync();
        var ad = Assert.Single(store.Campaigns);
        Assert.Equal(("ad", "New cuts", 425.75m, "University students", "Increase foot traffic"),
            (ad.Id, ad.Name, ad.Budget, ad.Audience, ad.Objective));
        Assert.Equal(("Ended", 58, 80, 140), (ad.Status, ad.Bookings, ad.Clicks, ad.Impressions));
        var deal = Assert.Single(store.Promotions);
        Assert.Equal(("deal", "Lunch cuts", "Choose from the haircut menu", "10% off"),
            (deal.Id, deal.Title, deal.Description, deal.DiscountLabel));
        Assert.Equal(("Paused", 55, 22, 350d), (deal.Status, deal.Views, deal.Redemptions, deal.Spend));
        await store.SetPromotionStatusAsync("deal", "Running");
        Assert.Equal("Scheduled", Assert.Single((await OpenAsync()).Promotions).Status);
    }

    [Fact]
    public async Task MigrationRepairsCollidingIdsOnlyOnce()
    {
        _storage.Json = """
            {"business":{}, "venues":[], "promotions":[],
             "campaigns":[{"id":"same","name":"Lunch"},{"id":"same","name":"Pastry"}]}
            """;
        var campaigns = (await OpenAsync()).Campaigns;
        Assert.Equal(new[] { "Lunch", "Pastry" }, campaigns.Select(c => c.Name));
        Assert.NotEqual(campaigns[0].Id, campaigns[1].Id);
        var reopened = await OpenAsync();
        Assert.Equal(campaigns.Select(c => c.Id), reopened.Campaigns.Select(c => c.Id));
        Assert.Equal(1, _storage.Writes);
    }

    [Fact]
    public async Task RestoresLegacyRiversideAfterOldActivateAction()
    {
        _storage.Json = _storage.Json!.Replace("Seasonal", "Active");
        Assert.Equal("Seasonal", (await OpenAsync()).GetVenue(Terrace)?.Status);
        Assert.Equal("Active", (await OpenAsync()).GetVenue(Barber)?.Status);
        Assert.Equal(1, _storage.Writes);
    }

    [Fact]
    public async Task ResumingSeasonalVenueRestoresSeasonalStatus()
    {
        var store = await OpenAsync();
        await store.SetVenueStatusAsync(Terrace, "Paused");
        store = await OpenAsync();
        Assert.Equal("Paused", store.GetVenue(Terrace)?.Status);
        await store.SetVenueStatusAsync(Terrace, "Active");
        Assert.Equal("Seasonal", (await OpenAsync()).GetVenue(Terrace)?.Status);
    }

    [Fact]
    public async Task InvalidDatesLeaveStorageAndDisplayedPromotionsUnchanged()
    {
        var store = await OpenAsync();
        var before = _storage.Json;
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddPromotionAsync(new()
        {
            VenueId = Barber, Title = "Haircuts", DiscountLabel = "10% off",
            StartDate = _today, EndDate = _today.AddDays(-1)
        }));
        Assert.Empty(store.Promotions);
        Assert.Equal(before, _storage.Json);
    }

    [Fact]
    public async Task QuotaFailureLeavesCampaignsUnchangedAndRetrySavesOnce()
    {
        var store = await OpenAsync();
        var before = _storage.Json;
        var changes = 0;
        store.Changed += () => changes++;
        Task AddCampaign() => store.AddCampaignAsync(new() { VenueId = Barber, Name = "Lunch" });

        _storage.QuotaExceeded = true;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(AddCampaign);
        Assert.IsType<JSException>(error.InnerException);
        Assert.Empty(store.Campaigns);
        Assert.Equal(before, _storage.Json);
        Assert.Equal(0, changes);

        _storage.QuotaExceeded = false;
        await AddCampaign();
        Assert.Equal(1, changes);
        Assert.Equal("Lunch", Assert.Single((await OpenAsync()).Campaigns).Name);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"schemaVersion":99,"business":{},"venues":[{"id":"venue-blue-harbor"}],"promotions":[],"campaigns":[]}""")]
    public async Task UnreadableOrNewerDataIsProtectedFromWrites(string json)
    {
        _storage.Json = json;
        var store = new PortalStore(Http, _storage);
        await store.EnsureLoadedAsync();
        Assert.NotNull(store.Error);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetVenueStatusAsync(Barber, "Paused"));
        Assert.Equal(store.Error, error.Message);
        Assert.Equal(0, _storage.Writes);
        Assert.Equal(json, _storage.Json);
    }

    [Fact]
    public async Task SeedTimeoutReportsAnErrorWithoutWritingData()
    {
        _storage.Json = null;
        using var http = new HttpClient(new TimeoutHandler()) { BaseAddress = new Uri("https://example.test/") };
        var store = new PortalStore(http, _storage);
        await store.EnsureLoadedAsync();

        Assert.NotNull(store.Error);
        Assert.Equal(0, _storage.Writes);
    }

    [Theory]
    [InlineData("views", "impressions")]
    [InlineData("redemptions", "clicks")]
    [InlineData("spend", "bookings")]
    public async Task AnyRecordedActivityBlocksDeletion(string promotionMetric, string campaignMetric)
    {
        _storage.Json = $$"""
            {"schemaVersion":1,"business":{},"venues":[{"id":"venue-blue-harbor"}],
             "promotions":[{"id":"deal","venueId":"venue-blue-harbor","{{promotionMetric}}":1}],
             "campaigns":[{"id":"ad","venueId":"venue-blue-harbor","{{campaignMetric}}":1}]}
            """;
        var store = await OpenAsync();
        Assert.False(store.CanRemovePromotion(Assert.Single(store.Promotions)));
        Assert.False(store.CanRemoveCampaign(Assert.Single(store.Campaigns)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RemovePromotionAsync("deal"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RemoveCampaignAsync("ad"));
        Assert.Single(store.Promotions);
        Assert.Single(store.Campaigns);
        Assert.Equal(0, _storage.Writes);
    }

    [Theory]
    [InlineData(-1d)]
    [InlineData(0d)]
    [InlineData(12.345)]
    public async Task InvalidDkkBudgetLeavesCampaignsUnchanged(double budget)
    {
        var store = await OpenAsync();
        var before = _storage.Json;
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddCampaignAsync(new()
        {
            VenueId = Barber, Name = "Lunch", Budget = (decimal)budget
        }));
        Assert.Empty(store.Campaigns);
        Assert.Equal(before, _storage.Json);
    }

    [Fact]
    public async Task OriginalEndDateIsExtendedOnlyOnce()
    {
        _storage.Json = """
            {"schemaVersion":1,"business":{"id":"biz-harbor-vine"},"venues":[{"id":"venue-nightingale"}],
             "promotions":[],"campaigns":[{"id":"camp-night-weekend","venueId":"venue-nightingale",
               "name":"Weekend Lounge Push","objective":"Drive reservations","audience":"Nightlife seekers 25–40",
               "budget":3900,"status":"Running","startDate":"2026-12-05","endDate":"2026-12-20",
               "impressions":4200,"clicks":186,"bookings":22}]}
            """;
        var store = await OpenAsync();
        var ad = Assert.Single(store.Campaigns);
        Assert.Equal(new DateOnly(2027, 1, 31), ad.EndDate);
        Assert.Equal(1, _storage.Writes);

        // The operator can still choose the old date after the upgrade.
        await store.UpdateCampaignAsync(ad.Id, new()
        {
            VenueId = ad.VenueId, Name = ad.Name, Objective = ad.Objective, Audience = ad.Audience,
            Budget = ad.Budget, StartDate = ad.StartDate, EndDate = new DateOnly(2026, 12, 20)
        });
        var reopened = Assert.Single((await OpenAsync()).Campaigns);
        Assert.Equal(new DateOnly(2026, 12, 20), reopened.EndDate);
        Assert.Equal(2, _storage.Writes);
    }

    [Theory]
    [InlineData("promo-chef-table", "25% off", null)]
    [InlineData("promo-chef-table", "20% off", "Paused")]
    [InlineData("promo-chef-table", "20% off", "Ended")]
    [InlineData("promo-user-copy", "20% off", null)]
    public async Task SampleUpdateSkipsEditsOverridesAndCopies(string id, string label, string? manual)
    {
        _storage.Json = $$"""
            {"schemaVersion":1,"business":{"id":"biz-harbor-vine"},"venues":[{"id":"venue-oak-room"}],
             "campaigns":[],"promotions":[{"id":"{{id}}","venueId":"venue-oak-room","title":"Chef’s Table Tuesday",
               "description":"20% off the tasting menu for parties of two or more on Tuesdays.",
               "status":"{{manual ?? "Running"}}","manualStatus":{{System.Text.Json.JsonSerializer.Serialize(manual)}},
               "startDate":"2026-11-10","endDate":"2026-12-31","discountLabel":"{{label}}",
               "views":2140,"redemptions":168,"spend":1050}]}
            """;
        var promo = Assert.Single((await OpenAsync()).Promotions);
        Assert.Equal(new DateOnly(2026, 12, 31), promo.EndDate);
        Assert.Equal(manual, promo.ManualStatus);
        Assert.Equal(0, _storage.Writes);
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new TaskCanceledException();
    }

    private async Task<PortalStore> OpenAsync()
    {
        var store = new PortalStore(Http, _storage);
        await store.EnsureLoadedAsync();
        Assert.Null(store.Error);
        return store;
    }

    // Keep only browser storage between loads, so tests exercise the real JSON round trip.
    private sealed class BrowserStorage : IJSRuntime
    {
        public string? Json { get; set; } = """
            {"business":{}, "venues":[{"id":"venue-blue-harbor","category":"Barbershop"},
              {"id":"venue-riverside","status":"Seasonal"}], "promotions":[], "campaigns":[]}
            """;
        public int Writes { get; private set; }
        public bool QuotaExceeded { get; set; }

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            InvokeAsync<T>(identifier, default, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Assert.Equal("crewhop.portal.data.v3", args![0]);
            if (identifier == "crewhopStorage.get")
                return new ValueTask<T>((T)(object)Json!);

            Assert.Equal("crewhopStorage.set", identifier);
            if (QuotaExceeded)
                throw new JSException("QuotaExceededError");

            Json = Assert.IsType<string>(args[1]);
            Writes++;
            return default;
        }
    }
}
