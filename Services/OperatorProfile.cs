using Microsoft.JSInterop;

namespace CrewHop.Portal.Services;

/// <summary>
/// The only profile is a client-side demo. This preference controls navigation
/// and has no authority over a server or any other user's data.
/// </summary>
public sealed class OperatorProfile(IJSRuntime js)
{
    public const string DemoEmail = "demo@crewhop.com";
    public const string DemoDisplayName = "Demo User";
    public const string DemoPassword = "demo";

    private const string StorageKey = "crewhop.operator.profile";
    private const string DemoProfile = DemoEmail + "|" + DemoDisplayName;

    public bool HasProfile { get; private set; }

    public async Task LoadAsync()
    {
        try
        {
            var saved = await js.InvokeAsync<string?>("crewhopStorage.get", StorageKey);
            HasProfile = string.Equals(saved, DemoProfile, StringComparison.OrdinalIgnoreCase);
            if (HasProfile)
            {
                await js.InvokeVoidAsync("crewhopStorage.watchSession", StorageKey, saved);
            }
        }
        catch (JSException)
        {
            // If site storage is blocked we can still show the login form.
            HasProfile = false;
        }
    }

    public async Task SignInAsync()
    {
        await js.InvokeVoidAsync("crewhopStorage.set", StorageKey, DemoProfile);
        await js.InvokeVoidAsync("crewhopStorage.watchSession", StorageKey, DemoProfile);
        HasProfile = true;
    }

    public async Task ClearAsync()
    {
        // Leave the business data in this browser for the next sign-in.
        await js.InvokeVoidAsync("crewhopStorage.remove", StorageKey);
        HasProfile = false;
    }
}
