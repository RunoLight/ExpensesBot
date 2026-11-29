# The Android app

`ExpensesBot.Mobile` is the Mini App's screens in a native Android shell (.NET MAUI Blazor Hybrid), plus two things only a phone can do:

- **Bank notifications become entries.** The user picks their bank apps. Each new notification from those apps goes to `POST /api/v1/capture/bank-message`, which records payments and answers "not a payment" for everything else. Notifications are queued on the phone and sent once it's online again.
- **Receipts by "Share".** A photo shared to ExpensesBot from the gallery or the camera is scaled down to 2560 px and sent to `POST /api/v1/capture/receipt`. The server reads the Russian fiscal QR code, or uses a vision model if `VISION_API_KEY` is set, and records the entry.

The screens themselves are the same as in Telegram, from `ExpensesBot.UI`.

## How it fits together

```mermaid
flowchart LR
    subgraph Phone
        M[ExpensesBot.Mobile<br/>MAUI + BlazorWebView] --> UI[ExpensesBot.UI<br/>shared Razor screens]
        L[BankNotificationListener] --> Q[CaptureQueue<br/>capture.json]
        S[Share → MainActivity] --> R[ReceiptUpload]
    end
    UI -- "Bearer eb_… (device token)" --> A[ExpensesBot.Api]
    Q -- /capture/bank-message --> A
    R -- /capture/receipt --> A
    M -. "t.me/bot?start=login_CODE" .-> B[Bot]
    B -- confirms --> A
```

| Piece | Where |
|---|---|
| Shared screens, API client, `DeviceSignIn`, `PhoneCapturePanel`, `CaptureQueue`, `IPhoneCapture` | `ExpensesBot.UI` (tested in `ExpensesBot.UI.Tests`) |
| Browser host (Telegram Mini App) | `ExpensesBot.Client` |
| Android host: `MauiProgram`, `MobileRoot`, `DeviceSession` (SecureStorage), `DeviceAuthHandler`, `FileCaptureStore`, `ReceiptUpload` | `ExpensesBot.Mobile` |
| Android specifics: `MainActivity` (share target), `BankNotificationListener`, `AndroidPhoneCapture` | `ExpensesBot.Mobile/Platforms/Android` |
| Sign-in through the bot | `ExpensesBot.Data/DeviceLogins.cs`, `POST /api/v1/device-login[/poll]`, `/start login_CODE` in the Worker |

### Signing in

There is no password. The app works like a TV signing in with a phone:

1. The app calls `POST /device-login` and gets a poll secret, a link code and a four-digit check code. It shows the check code and opens `t.me/<bot>?start=login_<code>` in Telegram.
2. The bot shows the device name and the same code, with **Sign in** and **Not me** buttons. Telegram already knows who the user is.
3. The app polls `POST /device-login/poll` with its secret. Once the user confirms, it receives a **device token** (an `ApiToken` with `IsDevice`) exactly once. A login lives 10 minutes.

A device token acts as the app itself, so it can do everything the Mini App can (unlike a personal access token for MCP). It appears in **Manage → Access tokens** as "📱 Device name". Revoking it signs the phone out: the next request gets a 401, and the app forgets the token and shows the sign-in screen.

The poll secret, not the link, is what fetches the token. Someone who sees the link can't sign in with it. A phishing link to someone else's login is answered by the check code and the "Not me" button.

## Building

### Once

```bash
dotnet workload install maui-android        # the MAUI Android workload (matches the SDK in global.json)
# Android SDK + platform the app targets, licenses accepted (or use Android Studio's SDK manager):
dotnet build ExpensesBot.Mobile -t:InstallAndroidDependencies -f net10.0-android \
  -p:AndroidSdkDirectory=$HOME/android-sdk -p:AcceptAndroidSDKLicenses=True
```

You need JDK 17 or newer (21 recommended; set `JAVA_HOME` or pass `-p:JavaSdkDirectory=…`). On Windows, Visual Studio with the ".NET Multi-platform App UI" workload sets all of this up. Pick the `ExpensesBot.Mobile` project, a device or an emulator, and press F5.

`ExpensesBot.Mobile` is **not** in `ExpensesBot.slnx`. `dotnet build` / `dotnet test ExpensesBot.slnx` and the CI workflow don't need the workload. Its logic that can be tested without a phone (the queue, the screens) lives in `ExpensesBot.UI` and is tested there.

### Debug, on a phone or an emulator

```bash
dotnet build ExpensesBot.Mobile -f net10.0-android -t:Run     # builds, installs and starts it on the connected device
```

Turn on USB debugging on the phone (Developer options), or start an emulator from Android Studio. Debug builds include the BlazorWebView developer tools: open `chrome://inspect` on the computer to inspect the web view.

### Settings

`ExpensesBot.Mobile/Resources/Raw/appsettings.json` uses the same keys as the Mini App's `wwwroot/appsettings.json`:

```json
{ "ApiBaseUrl": "https://expensesbot.redlightforge.com/", "BotUsername": "@expenses_shard_bot" }
```

For a local API, point `ApiBaseUrl` at the computer. On the emulator the host is reached as `http://10.0.2.2:5080/`. Plain HTTP also needs `android:usesCleartextTraffic="true"` in a debug manifest, so a tunnel URL is easier. The bot named in `BotUsername` must be the one connected to that API, since that's where you confirm the sign-in.

### Release `.apk`

```bash
dotnet build ExpensesBot.Mobile -f net10.0-android -c Release \
  -p:ApplicationVersion=2 -p:ApplicationDisplayVersion=1.1 \
  -p:AndroidSigningKeyStore=expensesbot.keystore -p:AndroidSigningKeyAlias=expensesbot \
  -p:AndroidSigningStorePass=env:KEYSTORE_PASSWORD -p:AndroidSigningKeyPass=env:KEYSTORE_PASSWORD
# → ExpensesBot.Mobile/bin/Release/net10.0-android/com.redlightforge.expensesbot-Signed.apk
```

- The `.apk` contains arm64 (phones) and x64 (emulators), about 30 MB. For Google Play you would build an `.aab`: `-p:AndroidPackageFormat=aab`.
- `ApplicationVersion` must grow with every release, or Android refuses the update. CI uses the run number.
- **The signing key is the app's identity.** Phones accept an update only if it's signed with the same key as the installed app. Make the key once and keep it (and its password) somewhere safe, outside the repository:

  ```bash
  keytool -genkeypair -v -keystore expensesbot.keystore -alias expensesbot -keyalg RSA -keysize 4096 -validity 10000
  ```

  Without a key, the build is signed with the SDK's debug key. That's fine for trying it out, but a later build signed with a different key can't update it.

## CI: `.github/workflows/android.yml`

It runs on changes to `ExpensesBot.Mobile/**` or `ExpensesBot.UI/**`, and on demand. It installs Java 21 and the workload, builds the release `.apk` and attaches it to the run as `ExpensesBot-android`.

- **Signing in CI:** add three repository secrets (Settings → Secrets and variables → Actions):
  - `ANDROID_KEYSTORE_BASE64`: the output of `base64 -w0 expensesbot.keystore`;
  - `ANDROID_KEYSTORE_PASSWORD`;
  - `ANDROID_KEY_ALIAS` (`expensesbot`).

  Without them the workflow warns and signs with a debug key.
- **A release:** push a tag `android-v1.1`. The display version becomes `1.1`, and the `.apk` is published as a GitHub release, where phones can download it.

  ```bash
  git tag android-v1.1 && git push origin android-v1.1
  ```

## Installing on a phone

1. Download `ExpensesBot.apk` from the GitHub release (or the CI run's artifact, unzipped) on the phone.
2. Open it and allow "Install unknown apps" for the browser or file manager when Android asks.
3. Open ExpensesBot → **Sign in** → Telegram opens the bot → check the code → **✅ Sign in**. Back in the app, you're in.
4. **Manage → 📱 This phone**:
   - **Allow in settings** → find ExpensesBot under Notification access and turn it on;
   - tick your bank apps. Apps that look like banks are listed first; use **Show all apps** for the rest.
5. To record a receipt: in the gallery, **Share** → ExpensesBot. A toast says what was recorded.

Some phones (Xiaomi, Huawei, Samsung with battery optimisation) stop background services. If notifications stop arriving, allow ExpensesBot to run in the background (Battery → No restrictions).

## Keeping it working

- **The shared screens change in `ExpensesBot.UI`.** The Mini App and the Android app both pick them up. Check that a change works without Telegram: `telegram.js` falls back for links, the theme, language and confirmations. Anything Telegram-only (the back button, haptics) must be optional.
- **Phone-only features go behind `IPhoneCapture`.** The UI shows them only when a host registers it, so the Mini App never sees them.
- **New API routes** need nothing special for the phone. The device token passes the same authorisation as the Mini App.
- **Updating .NET or MAUI:** bump `global.json`, then `dotnet workload update` (CI installs the matching workload by itself). `Microsoft.Maui.Controls` follows `$(MauiVersion)` from the workload. `Microsoft.Extensions.*` versions in `ExpensesBot.Mobile.csproj` are pinned by hand, because the project is outside central package management.
- **Android versions:** `SupportedOSPlatformVersion` is 26 (Android 8). Each year Google Play raises the required target API. The workload's default target follows it, so updating the workload is enough.
- **When notifications stop being recorded**, look at **Recent** in the phone panel. "not a payment" means the bank's text format isn't recognised yet: add the sample to `BankMessageParser` and its tests in the Data project. "waiting for the internet" means the phone is offline or the API is down.

## Limitations

- Android only. On iPhone, iOS doesn't let apps read other apps' notifications, so the iOS Shortcuts recipe (`/capture/payment`) stays the way there.
- CSV export from the profile downloads through the browser and doesn't work inside the app yet. Import does work.
- What has been checked: the release `.apk` builds and installs, and the .NET runtime starts and opens the web view on an x86_64 Android 14 emulator. The screens were not seen there: that emulator ran without hardware acceleration, and Chromium's renderer crashes under software CPU emulation. The screens themselves are tested with bUnit and work in the Mini App. The first run on a real phone (sign-in, notification access, a shared receipt) and real banks' notification texts still need checking.
