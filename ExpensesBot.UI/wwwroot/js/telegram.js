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

    // Keeps the page background (outside the app container) in the app's theme.
    applyTheme: function (dark) {
        document.documentElement.classList.toggle("dark", !!dark);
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
