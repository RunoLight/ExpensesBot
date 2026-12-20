// Telegram Mini App bridge used from Blazor through IJSRuntime.
window.telegramApp = {
    getInitData: function () {
        return window.Telegram?.WebApp?.initData ?? "";
    },

    getStartParam: function (key) {
        const webApp = window.Telegram?.WebApp;
        const startParam = webApp?.initDataUnsafe?.start_param
            ?? new URLSearchParams(webApp?.initData || "").get("start_param");
        if (!startParam) {
            return null;
        }
        if (key) {
            // Only return parameters meant for this key ("expense_1500_Lunch").
            return startParam.startsWith(key + "_")
                ? startParam.substring(key.length + 1)
                : null;
        }
        return startParam;
    },

    // The public demo: "?demo=ru" or "?demo=en" outside Telegram ("?demo" alone takes the browser's language).
    // Null inside Telegram or without the parameter.
    getDemoLanguage: function () {
        if (window.Telegram?.WebApp?.initData) {
            return null;
        }
        const demo = new URLSearchParams(location.search).get("demo");
        if (demo === null) {
            return null;
        }
        if (demo === "ru" || demo === "en") {
            return demo;
        }
        return (navigator.language || "en").toLowerCase().startsWith("ru") ? "ru" : "en";
    },

    // Outside Telegram (the Android app, a browser) the device's language stands in until the profile loads.
    getLanguageCode: function () {
        return window.Telegram?.WebApp?.initDataUnsafe?.user?.language_code
            ?? (window.Telegram?.WebApp?.initData ? null : navigator.language || null);
    },

    // Telegram's scheme inside the Mini App; the device's own (light/dark) anywhere else.
    isDarkTheme: function () {
        const webApp = window.Telegram?.WebApp;
        if (webApp?.initData) {
            return webApp.colorScheme === "dark";
        }
        return !!window.matchMedia?.("(prefers-color-scheme: dark)").matches;
    },

    // Same rule as Home.LoadThemeAsync: an explicit choice wins, otherwise follow Telegram.
    initialDarkTheme: function () {
        let saved = null;
        try {
            saved = localStorage.getItem("expensesTheme");
        } catch {
            // Storage can be unavailable (private mode, blocked site data).
        }
        return saved ? saved === "dark" : this.isDarkTheme();
    },

    // Keeps the page background (outside the app container) in the app's theme, and inside Telegram
    // takes Telegram's own colours when the app shows the same scheme as Telegram does.
    applyTheme: function (dark) {
        this._dark = !!dark;
        document.documentElement.classList.toggle("dark", this._dark);
        this._syncTelegramTheme();
    },

    // True only inside Telegram. The site loads telegram-web-app.js too, but has no initData;
    // the Android app doesn't load it at all.
    isTelegram: function () {
        return !!window.Telegram?.WebApp?.initData;
    },

    // Telegram's WebApp when the app runs inside Telegram with at least this Bot API version; null anywhere else,
    // so each native feature below quietly does nothing on the site and in the Android app.
    _webApp: function (version) {
        const webApp = window.Telegram?.WebApp;
        return webApp?.initData && webApp.isVersionAtLeast?.(version) ? webApp : null;
    },

    // Telegram's palette (its --tg-theme-* variables) replaces the app's while the schemes match;
    // an explicit choice of the other scheme keeps the app's own. Telegram's header and background follow.
    _syncTelegramTheme: function () {
        const webApp = this._webApp("6.1");
        const matches = !!webApp && (webApp.colorScheme === "dark") === this._dark;
        document.documentElement.classList.toggle("tg-theme", matches);
        if (!webApp) {
            return;
        }
        if (!this._themeListener) {
            this._themeListener = () => this._syncTelegramTheme();
            webApp.onEvent("themeChanged", this._themeListener);
        }
        try {
            const own = getComputedStyle(document.documentElement).getPropertyValue("--color-bg").trim();
            const color = matches ? "secondary_bg_color" : /^#[0-9a-f]{6}$/i.test(own) ? own : null;
            if (color) {
                webApp.setHeaderColor(color);
                webApp.setBackgroundColor(color);
                // The strip with the main button (Bot API 7.10).
                if (webApp.isVersionAtLeast("7.10")) {
                    webApp.setBottomBarColor(color);
                }
            }
        } catch {
            // Older clients refuse some colours: the default header is fine.
        }
    },

    // The native Back button, shown while a sheet or dialog is open; a press closes the newest one (.NET's BackStack).
    // False outside Telegram, where each sheet has its own close button.
    setBackButton: function (visible, dotNet) {
        const webApp = this._webApp("6.1");
        if (!webApp) {
            return false;
        }
        if (this._backHandler) {
            webApp.BackButton.offClick(this._backHandler);
            this._backHandler = null;
        }
        if (visible) {
            this._backHandler = function () { dotNet.invokeMethodAsync("OnTelegramBack"); };
            webApp.BackButton.onClick(this._backHandler);
            webApp.BackButton.show();
        } else {
            webApp.BackButton.hide();
        }
        return true;
    },

    // Telegram's main button under the app. False outside Telegram: the app then shows its own "+" button.
    setMainButton: function (text, visible, dotNet) {
        const webApp = this._webApp("6.1");
        if (!webApp) {
            return false;
        }
        const button = webApp.MainButton;
        if (this._mainHandler) {
            button.offClick(this._mainHandler);
            this._mainHandler = null;
        }
        if (visible) {
            this._mainHandler = function () { dotNet.invokeMethodAsync("OnTelegramMainButton"); };
            button.onClick(this._mainHandler);
            button.setParams({ text: text, is_active: true, is_visible: true });
        } else {
            button.hide();
        }
        return true;
    },

    // A tap felt in the hand: "success", "error" and "warning" for results, "select" for a choice,
    // "light"/"medium"/"heavy" for a press. Telegram only: the site and the Android app stay silent.
    haptic: function (kind) {
        const haptics = this._webApp("6.1")?.HapticFeedback;
        if (!haptics) {
            return;
        }
        if (kind === "success" || kind === "error" || kind === "warning") {
            haptics.notificationOccurred(kind);
        } else if (kind === "select") {
            haptics.selectionChanged();
        } else {
            haptics.impactOccurred(kind || "light");
        }
    },

    confirm: function (message) {
        const webApp = window.Telegram?.WebApp;
        // Native dialogs exist since Bot API 6.2; outside Telegram initData is empty.
        if (webApp?.initData && webApp.isVersionAtLeast?.("6.2")) {
            return new Promise(function (resolve) {
                webApp.showConfirm(message, function (ok) { resolve(!!ok); });
            });
        }
        return window.confirm(message);
    },

    // Inside Telegram a plain link would open in the Mini App's own webview; openLink
    // hands it to the browser instead.
    openLink: function (url) {
        const webApp = window.Telegram?.WebApp;
        if (webApp?.initData && webApp.openLink) {
            webApp.openLink(url);
        } else {
            window.open(url, "_blank", "noopener");
        }
    },

    ready: function () {
        const webApp = window.Telegram?.WebApp;
        if (!webApp) {
            return;
        }
        webApp.ready();
        webApp.expand();
        // Scrolling a long sheet must not swipe the whole Mini App closed (Bot API 7.7).
        if (webApp.initData && webApp.isVersionAtLeast?.("7.7")) {
            webApp.disableVerticalSwipes();
        }
        this._syncTelegramTheme();
    }
};

window.expensesUtils = {
    // Brings a field into view and puts the cursor in it (the first steps' "Record an expense").
    focus: function (id) {
        const element = document.getElementById(id);
        if (element) {
            element.scrollIntoView({ behavior: "smooth", block: "center" });
            element.focus({ preventScroll: true });
        }
    },

    readFileContent: function (fileInputElement) {
        return new Promise(function (resolve, reject) {
            const files = fileInputElement.files;
            if (!files || files.length === 0) {
                resolve(null);
                return;
            }
            const reader = new FileReader();
            reader.onload = function (e) {
                // Russian banks often export statements in Windows-1251: UTF-8 first, then that.
                const bytes = new Uint8Array(e.target.result);
                try {
                    resolve(new TextDecoder("utf-8", { fatal: true }).decode(bytes));
                } catch {
                    resolve(new TextDecoder("windows-1251").decode(bytes));
                }
            };
            reader.onerror = function () {
                reject(new Error("Error reading file"));
            };
            reader.readAsArrayBuffer(files[0]);
        });
    },

    downloadCsv: function (bytes, fileName) {
        const data = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
        const blob = new Blob([data], { type: "text/csv;charset=utf-8;" });
        const url = URL.createObjectURL(blob);
        const link = document.createElement("a");
        link.href = url;
        link.download = fileName;
        link.style.display = "none";
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        URL.revokeObjectURL(url);
    }
};
