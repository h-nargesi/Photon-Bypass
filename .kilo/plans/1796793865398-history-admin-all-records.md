# صفحه‌ی تاریخچه: ستون توضیحات + همه‌ی رکوردها برای ادمین

منبع: `TODO.md:5-7` (worktree `history-issues`؛ شاخه تا commit `5012f70` فقط TODO-commit دارد، code دست‌نخورده).

## هدف

1. **ستون توضیحات** در جدول تاریخچه رندر شود — داده و قرارداد موجود است، فقط `displayedColumns`/قالب غایب است (`history.component.ts:75-81`، `history.component.html` بدون `matColumnDef="description"`؛ کلید `history.columns.description` از قبل در `Frontend/public/texts/history.json:22` هست).
2. **ادمین بدون target همه‌ی رکوردها را ببیند** — امروز زنجیره‌ی `targetName=undefined → job.Target=self → WHERE Target=@user_id` فقط ردیف‌های خود ادمین را می‌دهد (`ResultHandlerController.cs:34`، `AccountApplication.cs:200-226`، `HistoryRepository.cs:10-21`).

## تصمیم‌های تأییدشده با کاربر

- **D1 — endpoint جدا:** `GET /api/account/history/all` جدید (admin-only، صفحه‌بندی سرور، `from/to/search`). endpoint فعلی `/api/account/history` و رفتار کاربر عادی/تارگت **دست‌نخورده**.
- **D2 — فقط Admin:** گیت `actor.Type.AtLeast(PanelUserType.Admin)` (Docs/40، فقط `AtLeast`). Manager مثل امروز per-target از پیکر هدر. غیر-ادمین روی endpoint جدید → `UserException` 403.
- **D3 — ستون‌ها:** ستون description اضافه (بعد از `title`). در حالت ادمین: «کاربر» (target هر ردیف) + «صادر کننده» (issuer). در حالت کاربر/تارگت: «صادر کننده» = issuer واقعی (رفع ناهم‌خوانی هدر `history.json:16` که «صادر کننده» بود ولی سلول target را چاپ می‌کرد). issuer خالی → «سیستم».
- **D4 — جستجوی سرور:** پارامتر `search` در endpoint جدید (LIKE روی Title/Description/Value + نام کاربرِ ردیف از join به PanelUser). فرانت در حالت ادمین با debounce ~300ms (الگوی user-picker). حالت کاربر عادی: فیلتر client-side امروز.

## جزئیات قطعی (غیرابهام، مطابق الگوهای پروژه)

- صفحه‌بندی دقیقاً الگوی wallet: `count(*)` + `order by Id desc offset/fetch` (`WalletRepository.cs:52-73`)؛ پاسخ `ApiResult<PagedResult<HistoryModel>>` (`Application/Model/PagedResult.cs`)؛ page-size پیش‌فرض ۲۰؛ `order by Id desc` روی PK کلاستر — بدون ایندکس جدید.
- در حالت ادمین مرتب‌سازی ستونی client-side غیرفعال (`[matSortDisabled]`) — ترتیب سرور newest-first؛ حالت کاربر sort امروز می‌ماند.
- per-row `Target`/`Issuer` با همان batch موجود `IPanelUserRepository.GetUsernamesByUserId` (IDهای target ∪ issuer، یک فراخوان) — الگوی فعلی issuer در `AccountApplication.cs:205-218`.
- رکوردهای کاربران deactivated در لیست همه می‌آیند (resolve با id، بدون `GetActiveUser`) — مسیر per-target برای deactivated همچنان بسته می‌ماند (خارج دامنه؛ ردیف‌ها در لیست همه قابل دیدن‌اند).
- `search` پارامتری/parameterized است؛ wildcardهای `%`/`_` عمداً پذیرفته (ادمین-only).

## مراحل اجرا (ترتیب کامیت: بک‌اند → فرانت → مستندات)

### ۱. بک‌اند — ریپازیتوری

- `Backend/Domain/Account/IHistoryRepository.cs`: علامت متد
  `Task<(List<HistoryEntity> Rows, int TotalCount)> GetAllHistory(DateTime? from, DateTime? to, string? search, int page, int page_size)`
- `Backend/Infrastructure/Repository/HistoryRepository.cs`: پیاده‌سازی — count + صفحه‌ی `order by Id desc offset @skip rows fetch next @take rows only`؛ فیلتر تاریخ روی `Created`؛ search:
  `(Title like @search or Description like @search or Value like @search or pu.Username like @search)` با `join PanelUser pu on pu.Id = History.Target` (نام جدول از `PanelUserRepository.TableName`).

### ۲. بک‌اند — اپلیکیشن

- `IAccountApplication` + `AccountApplication`: `GetAllHistory(int page, DateTime? from, DateTime? to, string? search)`.
  - actor: `PanelUserRepo.GetUser(JobContext.Value.Username)` (null → 403)؛ گیت `AtLeast(PanelUserType.Admin)`؛ پیام: «مشاهده‌ی همه رکوردها فقط برای ادمین مجاز است!» (UserException، httpCode 403 — الگوی `UserManagementApplication.RequireAdmin`).
  - اعتبارسنجی `page >= 1` (الگوی `WalletApplication.GetHistory:176-187`).
  - نگاشت به `HistoryModel` با per-row `Target`/`Issuer` (batch `GetUsernamesByUserId`)؛ بازگشت `PagedResult<HistoryModel>`.

### ۳. بک‌اند — کنترلر

- `Backend/Portal/Controllers/AccountController.cs`:
  `[HttpGet("history/all")]` → `await LoadJobContextAsync();` (بدون target) → `application.GetAllHistory(page, request.FromDateTime, request.ToDateTime, search)`.
  امضا: `[FromQuery] int page = 1, [FromQuery] HistoryRequest request, [FromQuery] string? search` — DTO موجود `HistoryRequest` (from/to) بازاستفاده می‌شود؛ DTO جدید لازم نیست.

### ۴. بک‌اند — moq + تست‌ها

- `Backend/Tests/Mock/MockLocalRepository/HistoryRepositoryMoq.cs`: setup `GetAllHistory` (فیلتر from/to + LIKE فقط روی Title/Description/Value — جستجوی username در moq پوشش داده نمی‌شود، تست real-DB می‌گیرد).
- تست اپلیکیشن (Facts/Application، هم‌سایه‌ی `WalletThresholdServiceTest`): ادمین → ردیف‌ها با target/issuer هر ردیف؛ غیر-ادمین/Manager → 403؛ ردیف کاربر deactivated شامل می‌شود؛ page نامعتبر.
- تست real-DB: `Backend/Tests/Facts/LocalDatabase/HistoryRepositoryTest.cs` کیس `GetAllHistory` — صفحه‌بندی/ترتیب نزولی Id، search روی Title/Description/Value/username، پنجره‌ی from/to، صحت count. seed نام‌کاربری یکتا طبق قرارداد کلاس.

### ۵. فرانت‌اند

- `@models/data-model/history-record.ts`: `issuer?: string`.
- `history.service.ts`: `loadAll(page?, from?, to?, search?)` → `GET ${ACCOUNT_API_URL}/history/all`.
- `history.component.ts`:
  - `allMode = user_service.isAdmin && !user_service.targetName`؛ **اولین load بعد از resolve شدن `user_service.user()`** (انتخاب endpoint درست؛ سپس reload روی `onTargetChanged` موجود).
  - حالت allMode: صفحه‌بندی سرور (`onPage(pageEvent)` → `loadAll(pageIndex+1)`)؛ تغییر from/to → صفحه ۱؛ ورودی جستجو → debounce 300ms → `search` (به‌جای `dataSource.filter`). حالت غیر-ادمین: رفتار امروز.
  - `displayedColumns` داینامیک: allMode = `[eventTimeTitle, target, issuer, category, title, description, value]`؛ غیر-ادمین = `[eventTimeTitle, issuer, category, title, description, value]`. `[matSortDisabled]` در allMode.
  - هلپر نمایش issuer: `row.issuer ?? translate('history.issuer-system')`.
- `history.component.html`: `matColumnDef="description"` (سلول `{{ row.description }}`، بعد از title)؛ ستون target → `{{ row.target }}` (per-row)؛ ستون issuer جدید. هر دو container استاتیک تعریف می‌شوند، کنترل با `displayedColumns`.
- `Frontend/public/texts/history.json`: `columns.target` → «کاربر»؛ `columns.issuer` → «صادر کننده»؛ `issuer-system` → «سیستم».
- `history.component.spec.ts`: به‌روزرسانی — flush `get-user` قبل از history؛ غیر-ادمین → همان endpoint قبلی؛ ادمین بدون target → `/api/account/history/all` با page/from/to/search؛ صفحه ۲ با onPage؛ سلول description/issuer (fallback «سیستم») رندر می‌شود.

### ۶. مستندات و TODO (همان تغییر)

- سند تصمیم جدید `Docs/43-history-admin-all-records.md` (D1–D6: endpoint جدا، گیت ادمین، ستون‌ها + رفع برچسب، search سرور، الگوی صفحه‌بندی wallet، ستون description) — سبک Docs/28–30.
- `Docs/08-portal-api.md`: ردیف endpoint جدید.
- `Docs/18` §۴ ماتریس: ردیف تست‌های جدید.
- `Docs/38` §۵: ثبت نتیجه `yarn check-theme`.
- ریشه `TODO.md:5-7`: تیک با تاریخ + ارجاع Docs/43.
- `AGENTS.md`: ردیف Docs/43 در Index.

## اعتبارسنجی

```
dotnet build Backend/Photon-Bypass.sln
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite!=Vm'   # شامل tier Mssql برای تست real-DB
cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless    # spec های history
cd Frontend && yarn check-theme
```

## خارج از دامنه (ثبت‌شده)

- دیدن per-target کاربر deactivated (ردیف‌هایش در لیست همه قابل مشاهده‌اند — workaround).
- Manager بدون target → رکوردهای زیرمجموعه (D2).
- معنای حسابرسی Issuer در تسویه (Docs/40 D8 باز) — فقط سطح نمایش.
- مرتب‌سازی ستونی سمت سرور در حالت ادمین (ترتیب ثابت newest-first).
- کلید مرده‌ی `columns.price` در history.json (قیمت در ستون value با printMoney می‌ماند).
- mock برای endpoint جدید در `fake-data.ts` (حالت dev-fake).

## ریسک‌ها

- **مسابقه‌ی هویت در اولین load:** اگر قبل از resolve شدن `user()` درخواست شلیک شود endpoint اشتباه صدا زده می‌شود → تسک ۵ اول load را به `user()` گره می‌زند (spec ها هم get-user را flush می‌کنند).
- **هزینه count(*) در هر صفحه:** همان wallet-الگو؛ پذیرفته.
- **تغییر رفتار پیش‌فرض ادمین:** بدون target از این پس «همه» را می‌بیند نه فقط خودش؛ برای دیدن ردیف‌های خودش/یک کاربر، target را از پیکر هدر انتخاب می‌کند (مطابق خواسته‌ی TODO).
