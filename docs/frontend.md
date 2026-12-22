# Frontend

The screens are plain Razor components and two stylesheets in `ExpensesBot.UI` (a Razor class library): no CSS framework, no SCSS, no build step. Two hosts use them: `ExpensesBot.Client` (Blazor WebAssembly, the Telegram Mini App) and `ExpensesBot.Mobile` (the Android app). Static files are served to both at `_content/ExpensesBot.UI/`.

| File | Purpose |
|---|---|
| `wwwroot/css/tokens.css` | Design tokens: colours, typography, radii, shadows. One `.expenses-app.dark` block overrides them for the dark theme; inside Telegram, `html.tg-theme` (in `app.css`) maps them onto the user's Telegram theme. |
| `wwwroot/css/app.css` | Base styles and component styles (BEM: `card`, `card__header`, `btn--primary`), plus Blazor's loading and error UI. |
| `wwwroot/js/telegram.js` | Telegram Mini App bridge (`initData`, start parameter, theme, language, native confirm dialogs, the Back and main buttons, haptics, header colours) and CSV file helpers. Every native call checks that it runs inside Telegram and its Bot API version, so on the site and in the Android app it does nothing and the page keeps its own buttons. |
| `Localization/UiText.cs` | Every UI string in English and Russian; `LanguageState` holds the current one and `App.razor` cascades it to all components. |

The page is put together in three layers:

- `Pages/Home.razor` is the shell: which tab is open, links into the app (`?open=…`), Telegram's own buttons, and signing in.
- `Sections/` has a section per tab (and the add sheet, the edit and profile dialogs). A section makes the API calls of its tab and says what changed.
- `State/HomeState` holds what several tabs show and knows which reloads a change calls for; `HistoryFeed` and `SummaryFeed` page and filter within it.

Each panel in `Components/` owns only its form and its open or closed state, and reports back through callbacks.

| Component | Purpose |
|---|---|
| `AppHeader` | Title, help and the profile button (showing the display currency) |
| `TabBar` | The sections as a bar along the bottom: Home (summary and history by day), Accounts, Capital, Reports (charts and reports), Planning, More (categories, wallets, MCP, auto-capture) |
| `Icon` | Interface icons as inline SVG in one stroke style (Lucide shapes); emoji stay for categories and accounts |
| `RowActions` | A row's actions behind one “⋯” button, spelled out in a sheet; changing ones are hidden in the read-only demo |
| `TrendChart`, `MonthBars`, `LineChart` | A balance by month as a line on a scale that hugs the values, flows by month as bars; tapping shows a month's value |
| `Accounts` | Accounts of the shown book with balances and the total, ⇄ transfers (exchange with two amounts), ⚖️ reconciling with the bank, recent transfers and corrections |
| `ContextSwitch` | “👤 Mine · 👥 Family”: whose entries the summary, charts and history show (and where new ones go); hidden without wallets |
| `ProfileModal` | Display and entry currencies, where new entries go, “💡 Suggest an idea” (opens `FeedbackModal`), language, theme, CSV import and export, account deletion; at the bottom the open-source note, links to the repository and to issues for feedback, and the app and server versions |
| `HelpModal` | In-app guide: bot notifications, bot commands, currencies, recurring rules, budgets, goals |
| `Modal` | A sheet from the bottom on a phone, a card on a wide screen; registers with `BackStack` so Telegram's Back button closes it |
| `PanelHeader` | Panel title with an add/close toggle and optional extra buttons |
| `TypeToggle`, `CurrencySelect`, `CategorySelect` | Form inputs shared by every form (`@bind-Value`) |
| `ProgressCard`, `ProgressBar` | Budget and goal cards with a coloured progress bar |
| `BarRow`, `PieChart` | Breakdown charts (hand-rolled SVG, culture-invariant); a category has one colour in all of them |
| `TagSelector`, `TagChip` | Tag picking and creation in the transaction form; read-only tag labels in history |
| `TransactionList`, `SearchFilterBar` | History with client-side search, category and tag filters, and sort |
| `EmptyState`, `ErrorBanner` | Placeholders and dismissible errors |

Conventions: colours come from tokens, never inline styles except data-driven values (bar widths, category and tag colours); confirmations go through `IJSRuntime.ConfirmAsync`, which uses Telegram's native dialog inside the Mini App.
