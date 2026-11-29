namespace ExpensesBot.Mobile.Services;

/// <summary>
/// The device token the bot handed out at sign-in, kept in Android's keystore-backed SecureStorage.
/// The token is the only credential on the phone; signing out (or the server refusing it) forgets it.
/// </summary>
public sealed class DeviceSession
{
    private const string TokenKey = "device_token";

    private string? token;
    private bool loaded;

    public event Action? Changed;

    public string? Token => token;

    public bool IsSignedIn => token is not null;

    /// <summary>"Pixel 8": what the bot and the token list call this phone.</summary>
    public static string DeviceName
    {
        get
        {
            var name = DeviceInfo.Current.Name;
            var model = DeviceInfo.Current.Model;
            return string.IsNullOrWhiteSpace(name) || name.Equals(model, StringComparison.OrdinalIgnoreCase)
                ? $"{DeviceInfo.Current.Manufacturer} {model}".Trim()
                : name;
        }
    }

    public async Task LoadAsync()
    {
        if (loaded)
            return;

        try
        {
            token = await SecureStorage.Default.GetAsync(TokenKey);
        }
        catch (Exception)
        {
            // A keystore that can't decrypt (the app reinstalled over old data): sign in again.
            SecureStorage.Default.Remove(TokenKey);
            token = null;
        }

        loaded = true;
    }

    public async Task SignInAsync(string newToken)
    {
        await SecureStorage.Default.SetAsync(TokenKey, newToken);
        token = newToken;
        loaded = true;
        Changed?.Invoke();
    }

    public void SignOut()
    {
        if (token is null)
            return;

        SecureStorage.Default.Remove(TokenKey);
        token = null;
        Changed?.Invoke();
    }
}
