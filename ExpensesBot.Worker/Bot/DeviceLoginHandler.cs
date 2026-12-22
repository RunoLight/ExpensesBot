using ExpensesBot.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>The Android app's sign-in: "/start login_CODE" shows the device and its check code, the buttons answer it.</summary>
public sealed class DeviceLoginHandler : IBotButtons
{
    private const string Prefix = "dl:";

    public async Task AskAsync(BotContext context, string code, CancellationToken ct)
    {
        var t = context.Text;
        if (await DeviceLogins.FindWaitingAsync(context.Db, code, context.Now, ct) is not { } login)
        {
            await context.SendAsync(t.DeviceLoginExpired, ct);
            return;
        }

        await context.SendAsync(t.DeviceLoginAsk(login.DeviceName, login.CheckCode), ct, Keyboard.Row(
            Button.Press(t.DeviceLoginApprove, $"{Prefix}{login.Id}:1"),
            Button.Press(t.DeviceLoginDeny, $"{Prefix}{login.Id}:0")));
    }

    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        if (!TryParse(data, out var loginId, out var approve))
            return false;

        var user = await context.GetUserAsync(ct);
        var device = await context.Db.DeviceLogins.AsNoTracking()
            .Where(x => x.Id == loginId)
            .Select(x => x.DeviceName)
            .FirstOrDefaultAsync(ct);
        var answered = await DeviceLogins.AnswerAsync(context.Db, loginId, user.Id, approve, context.Now, ct);

        await context.ShowAsync(
            !answered ? context.Text.DeviceLoginExpired
            : approve ? context.Text.DeviceLoginApproved(device ?? "Android")
            : context.Text.DeviceLoginDenied, ct);
        return true;
    }

    /// <summary>"dl:42:1" approves login 42, "dl:42:0" refuses it.</summary>
    public static bool TryParse(string data, out long loginId, out bool approve)
    {
        loginId = 0;
        approve = false;
        if (!data.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        var parts = data[Prefix.Length..].Split(':');
        if (parts.Length != 2 || !long.TryParse(parts[0], out loginId) || parts[1] is not ("0" or "1"))
            return false;

        approve = parts[1] == "1";
        return true;
    }
}
