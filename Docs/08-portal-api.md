# Docs/08-portal-api.md — REST API surface

> **English summary**: Seven controllers under `/api/[controller]`. JWT Bearer auth, key/issuer from `appsettings.json` (`Issuer:Code` Base64, `Issuer:Name`), token valid 1 hour (`expires_in=3600`). All controllers extend `ResultHandlerController`, which runs `LoadJobContext(target?)` to validate multi-account access and returns `ApiResult`/`ApiResult<T>`. The table below is verified against `Backend/Portal/Controllers/*.cs`.

## Authentication (احراز هویت)

- **JWT Bearer** در `AddPortalServices` (`Backend/Portal/ServiceFactory.cs:16`).
- کلید امضا از `Configuration["Issuer:Code"]` (رشته‌ی Base64) به `SymmetricSecurityKey` تبدیل و روی `IdentityHelper.Key` (static) ست می‌شود.
- Issuer/Audience از `Configuration["Issuer:Name"]`. اعتبارسنجی issuer/audience/lifetime/signing-key همگی فعال؛ `ClockSkew = Zero`.
- صدور توکن در `AuthController.Login` (`AuthController.cs:44`) → `expires_in = 3600`.
- سرویس احراز هویت توکن را در هدر `Authorization: Bearer <token>` می‌خواند (frontend).

## Anonymous-auth protection (کپچای adaptive + rate-limit تفکیک‌شده)

- چهار endpoint بی‌نام `AuthController` (token/register/forget-pass/reset-pass) با فیلتر `RequireCaptchaAttribute` گیت می‌شوند. کپچا به‌صورت پیش‌فرض لازم نیست؛ بعد از `FailureThreshold` نتیجه‌ی ناموفق (exception یا `ApiResult.Code >= 400`) از یک IP در پنجره‌ی لغزان `FailureWindowMinutes`، فقط برای آن IP اجباری می‌شود؛ موفقیت (2xx) شمارنده را صفر می‌کند (`CaptchaService`, IMemoryCache، تک‌instance پلزک).
- پاسخ کپچا فقط از طریق هدرهای `X-Captcha-Id`/`X-Captcha-Code` می‌آید (مدل‌های body دست‌نخورده ماندند)؛ هر Validate یک بار مصرف است — یک کپچا = یک تلاش.
- سیگنال «کپچا لازم/نادرست»: `ApiResult { Code = 428, Message = "کد امنیتی نامعتبر یا لازم است!" }` روی HTTP 200 (قرارداد ApiResult؛ فرانت `result.code === 428` را چک و تصویر را refresh می‌کند).
- rate-limit از bucket مشترک کنترلری به policy per-action تفکیک شد: `auth` (token؛ `/account/change-pass` و `/vpn/change-ovpn` همان bucket را نگه داشتند — M34)، `forget` ۳/دقیقه، `register` ۵/دقیقه، `reset` ۵/دقیقه، `captcha` ۳۰/دقیقه. مقادیر از `RateLimitOptions:{policy}:PermitLimit|WindowSeconds` با fallback به کلیدهای سراسری `RateLimitOptions:PermitLimit|WindowSeconds` (مهم برای تست‌ها) خوانده می‌شوند؛ پارتیشن IP کلاینت.
- تنظیمات در `CaptchaOptions` (bind + validate روی start)؛ غیرفعال‌سازی با `CaptchaOptions:Enabled=false`.

## Base controller & result contract

- `ResultHandlerController` (`Backend/Portal/Basical/ResultHandlerController.cs:12`) کلاس پایه‌ی همه‌ی کنترلرها (به‌جز `BasicsController` که مستقیم `ControllerBase` را استفاده می‌کند).
- **`LoadJobContext(string? target)`** (`:18`): `Username` را از Identity، `Target` را از پارامتر (یا همان Username) می‌گذارد؛ اگر `target` متفاوت از کاربر باشد، `IAccessService.CheckAccess` را می‌زند و در صورت رد، `UserException(403)` پرتاب می‌کند. همیشه `JobContext.Target` را بخوانید، نه query خام.
- **`ApiResult`** (`Shared/Result/ApiResult.cs`): `Code` (short)، `Message` (نمایش به کاربر)، `Developer` (فقط dev)، و در نسخه‌ی generic، `Data`. `MessageMethod` حذف شد (prop مرده — Docs/32). هر دو کانال پاسخ (in-band کنترلر و مسیر exception) یکسان camelCase سریال می‌شوند (Docs/32 D2): `{"code":400,"message":"…","developer":null}`.
- کمکی‌های static روی کنترلر پایه: `SafeApiResult` (null → 204)، `UnauthorizedApiResult` (401)، `BadRequestApiResult`.

## Exception middleware

`Backend/Portal/Basical/ExceptionHandlingMiddleware.cs` — مدل دومرحله‌ای خطا (Docs/32 D1):
- **business** = `UserException` → کد از `HttpCode` یا `400`، پیام فارسی امن از `UserMessage` → `Log.Warning`.
- **system** = هر استثنای دیگر → `500` + پیام ثابت `"خطای غیرمنتظره‌ای رخ داده است!"` → `Log.Error`.
- سطح لاگ از کلاس استثنا تعیین می‌شود (Docs/32 D4)، نه از `Code`.
- بدنه با `JsonOptions` حل‌شده از `RequestServices` (همان سریال‌کننده‌ی کنترلرها؛ fallback `JsonSerializerDefaults.Web`) سریال می‌شود — پاسخ exception-path هم camelCase است و فرانت `code`/`message` را می‌خواند.
- نسخه‌ی Development (`ExceptionHandlingMiddlewareInDevelopment`): علاوه بر موارد بالا، `Developer` را با `Message + StackTrace + زنجیره‌ی inner` پر می‌کند — فقط در body محیط Development، UI رندرش نمی‌کند.
- انتخاب نسخه بسته به `app.Environment.IsDevelopment()` در `Program.cs`.

## Endpoint table (جدول endpointها)

> Auth: **Y** = `[Authorize]` لازم، **N** = عمومی. `target` در ستون Input یعنی query/body اختیاری `target`.

| Method | Path | Input | Controller:Method | Auth | Notes |
|---|---|---|---|---|---|
| GET | `/api/basics/prices` | — | `BasicsController.GetPrices` | N | لیست پلن‌ها/قیمت‌ها برای صفحه‌ی Home. |
| GET | `/api/auth/captcha` | — | `AuthController.Captcha` | N | کپچای تصویری خودمیزبان (SkiaSharp PNG data-url)؛ پاسخ در `IMemoryCache` با TTL `CodeExpirySeconds`، **single-use**. policy `captcha` (پیش‌فرض ۳۰/دقیقه — محافظت CPU). |
| POST | `/api/auth/token` | body `TokenRequest` + headers `X-Captcha-Id`/`X-Captcha-Code` (اختیاری) | `AuthController.Login` | N | لاگین؛ خروجی `access_token`/`token_type`/`expires_in`. policy `auth` (۱۰/دقیقه). بعد از آستانه خطای IP، کپچا اجباری → بدون/با کد نادرست `ApiResult {Code=428}` روی HTTP 200. ردِ لاگین (کاربر ناشناخته / کلمه‌ی عبور غلط / اکانت غیرفعال — Docs/14 L12): `ApiResult { Code = 401, Message = خنثی و یکسان برای هر سه }` روی HTTP 200؛ بدون سیگنال enumeration. |
| POST | `/api/auth/forget-pass` | body `ResetPasswordRequest` + headers `X-Captcha-*` (اختیاری) | `AuthController.ForgetPassword` | N | ارسال کد بازنشانی. policy `forget` (۳/دقیقه)؛ همان گیت کپچای adaptive (428). |
| POST | `/api/auth/reset-pass` | body `ChangePasswordRequest` + headers `X-Captcha-*` (اختیاری) | `AuthController.ResetPassword` | N | تغییر پسورد با کد. policy `reset` (۵/دقیقه)؛ همان گیت کپچای adaptive (428). |
| POST | `/api/auth/register` | body `RegisterModel` + headers `X-Captcha-*` (اختیاری) | `AuthController.Register` | N | ثبت‌نام. policy `register` (۵/دقیقه)؛ همان گیت کپچای adaptive (428). |
| GET | `/api/account/get-user` | — | `AccountController.GetUser` | Y | اطلاعات کاربر جاری + لیست اکانت‌های VPN (**همهٔ وضعیت‌ها** شامل Deactivated — Docs/31 D1؛ هر ردیف با `realmName` + `realmTitle` + `planExhausted`؛ UI فقط `realmTitle` را نشان می‌دهد — Docs/24 D6). |
| GET | `/api/account/full-info` | `?target` | `AccountController.GetFullInfo` | Y | اطلاعات کامل target. |
| POST | `/api/account/edit-user` | `?target` + body `EditUserModel` | `AccountController.EditUser` | Y | ویرایش اطلاعات target (نام/نام‌خانوادگی/ایمیل/موبایل؛ حداقل یکی از ایمیل/موبایل؛ تغییر ایمیل/موبایل فلگ تأیید آن را بازنشانی می‌کند؛ target باید فعال باشد؛ تکراری → 409). **IDEAS 5 D8**: ویرایش توسط دیگری (`actor ≠ target`) یک ردیف History روی target می‌نویسد (`Category=Action`, `Title=مدیریت`); مسیر self بدون History. مصرف‌کننده‌ی جدید: کارت کاربر در `/users` (همان endpoint، بدون endpoint جدید). |
| POST | `/api/account/change-pass` | body `ChangePasswordRequest` | `AccountController.ChangePassword` | Y | تغییر پسورد لاگین (بر اساس کاربر جاری). |
| GET | `/api/account/history` | `?target` + query `HistoryRequest` | `AccountController.GetHistory` | Y | تاریخچه‌ی target. |
| GET | `/api/account/history/all` | query `HistoryRequest` + `?page=1` + `?search` | `AccountController.GetAllHistory` | Y | **Admin-only (Docs/43 D1/D2)**: همه‌ی رکوردها، newest-first و صفحه‌بندی سرور (`PagedResult<HistoryModel>`، اندازه ۲۰)؛ search = LIKE روی Title/Description/Value + نام کاربر target؛ هر ردیف `target`/`issuer` خودش را حمل می‌کند؛ ردیف کاربر deactivated شامل است؛ غیر-ادمین → 403. |
| GET | `/api/vpn/accounts` | `?target` | `VpnController.GetAccounts` | Y | لیست اکانت‌های VPN کاربر (یا زیرمجموعه) — سوییچر اکانت (Docs/22 §5)؛ **همهٔ وضعیت‌ها شامل Deactivated — هدفِ تمدیدِ احیا، Docs/31 D1**؛ هر ردیف `realmName` + `realmTitle` + `planExhausted` (وضعیت مشتق «اتمام پلن»، Docs/31 D2) دارد و UI فقط `realmTitle` را نشان می‌دهد (Docs/24 D6). |
| POST | `/api/vpn/change-ovpn` | body `ChangeOvpnRequest` (`AccountId`) | `VpnController.ChangeOvpnPassword` | Y | تغییر پسورد/چرخش UUID اکانت VPN؛ نیازمند تأیید پسورد اکانت. |
| GET | `/api/vpn/send-cert-email` | `?accountId` | `VpnController.SendCertEmail` | Y | ایمیل کانفیگ/گواهی به مالک اکانت. |
| GET | `/api/vpn/config-info` | `?accountId` | `VpnController.ConfigInfo` | Y | kind دیتاپلین + لینک vless زنده (فقط x-ui). |
| GET | `/api/vpn/download` | `?accountId` | `VpnController.DownloadConfig` | Y | دانلود واحد کانفیگ (endpoint جداگانه‌ی `download-cert` حذف شد): x-ui → `{username}.txt` با ساختار عنوان/مقدار دوخطی (قاعده‌ی RTL/LTR) + URLهای برندینگ؛ OpenVPN → `{username}.zip` شامل `config.ovpn` (عین گواهی) + `connection-info.txt`. مقادیر استاتیک از `BrandingOptions` می‌آیند. |
| GET | `/api/vpn/traffic-data` | `?accountId` | `VpnController.TrafficData` | Y | داده‌های ترافیک (نمودار ۳۱ روزه): `labels` = عدد روز شمسی (`D2`) که روی روزِ یکمِ هر ماه با نام ماه برج جایگزین می‌شود؛ `tooltipLabels` هم‌اندیس با `labels`، تاریخ کاملِ بدون سال («07 آذر») برای تولتیپ نمودار. |
| GET | `/api/connection/current-con-state` | `?target` | `ConnectionController.GetCurrentConnectionState` | Y | وضعیت اتصال‌های فعال. |
| POST | `/api/connection/close-con` | body `CloseConnectionRequest` | `ConnectionController.CloseConnection` | Y | بستن کانکشن (`Server` + `SessionId`). |
| GET | `/api/plan/realms` | — | `PlanController.GetRealms` | Y | realmهای قابل انتخاب خرید: `Id` + `Name` + `Title` + `IsSelectable` — UI فقط `Title` (متن نمایشی، fallback به `Name`) را نشان می‌دهد (Docs/22 D4، Docs/24 D6). |
| GET | `/api/plan/suggest-username` | `?target` | `PlanController.SuggestUsername` | Y | پیشنهاد سیستم برای یوزرنیم VPN بعدی (D3)؛ `?target` (Docs/44) پایه را پیشوندِ مالکِ ازطرف می‌کند و همان گیت‌های NewAccount را می‌گیرد (access-check از `LoadJobContext(target)`). |
| GET | `/api/plan/plans` | `?accountId?&realmId?&target?` | `PlanController.GetPlans` | Y | فهرست پلن‌های فعال گروه قیمت برای فرم خرید (Docs/34 D1): با `accountId` realm پیش‌فرض realm اکانت است (`realmId` دوباره‌انتخاب stale)؛ بدون اکانت `realmId` الزامی و `target?` مالک on-behalf. ردیف `PlanChoice`: هویت + شش کرانهٔ محور (`DaysBase/Ceiling`, `TrafficBaseBytes/Ceiling` بایت, `Connections…`, `Bandwidth…`) — جفت null = محور باز. |
| GET | `/api/plan/plan-state` | `?accountId` | `PlanController.GetPlanState` | Y | وضعیت پلن اکانت (از `TotalPlanState`). |
| POST | `/api/plan/refresh-plan-state` | body `RefreshPlanStateRequest` (`AccountId`) | `PlanController.RefreshPlanState` | Y | **Docs/43 D9**: همگام‌سازی لحظه‌ای مصرف اکانت از data-plane، سپس همان `PlanStateModel`. realm مشغول ⇒ `UserException` («چند ثانیه بعد دوباره تلاش کنید.»)؛ data-plane بدون توانایی (User Manager / RadiusDesk) ⇒ وضعیت جاری بدون همگام‌سازی. دکمه‌ی «به‌روزرسانی مصرف» در کارت پلن داشبورد فقط با `plan-info.supportsTrafficRefresh` نمایش داده می‌شود و هیچ فراخوانی خودکاری روی بارگذاری صفحه نیست. |
| GET | `/api/plan/plan-info` | `?accountId` | `PlanController.GetPlanInfo` | Y | اطلاعات پلن جاری + `RequiresRealmChoice` (D6) + قابلیت‌های data-plane: `SupportsOvpnCert`، `SupportsPasswordChange`، `SupportsCredentialRotation` و `SupportsTrafficRefresh` (Docs/43 D4 — این یکی از dispatcher پرسیده می‌شود، نه از نوع سرور). |
| POST | `/api/plan/estimate` | body `RenewalRequest` (`AccountId?`, `RealmId?`, `Target?`) | `PlanController.Estimate` | Y | برآورد قیمت، دقیقاً مثل خود خرید (Docs/34 D3): state زندهٔ پلن، realm دوباره‌انتخاب‌شده روی اکانت stale (realm روی غیر-stale دور ریخته می‌شود)، و شاخهٔ بدون اکانت (خرید اول: `RealmId` الزامی). فقط محورهایی که پلن محدود کرده‌اند لازم‌اند (Docs/29) — مقدار جاافتاده/خارج از محدوده از application با پیام کاربر پس زده می‌شود. `PlanId?` (null = گروه باید یک پلن فعال داشته باشد). |
| POST | `/api/plan/renewal` | body `RenewalRequest` (`AccountId`, `RealmId?`) | `PlanController.Renewal` | Y | صدور فاکتور تمدید؛ `RealmId` برای اکانت stale الزامی (D6) و با تسویه مهاجرت realm اجرا می‌شود. فاکتور و بدهی روی کیف پرداخت‌کننده صادر می‌شود: کاربر هدف برای ادمین (هدف باید `AllowSelfService` داشته باشد)، عامل برای بقیه. پاسخ `RenewalResult { currentPrice, invoiceCode?, payer? }` — `payer` یوزرنیم صاحب کیف؛ فرانت صفحهٔ پرداخت را در نمای او باز می‌کند. |
| POST | `/api/plan/new-account` | body `NewAccountRequest` (`Username?`, `RealmId`, `Target?`, پلن) | `PlanController.NewAccount` | Y | خرید اول (D9): فاکتور با اکشن route-only `n|{vpn}t|{owner}o|{realm}r`؛ تسویه، اکانت VPN + اولین Renewal را اتمیک با نقل‌قول فاکتور می‌سازد. `Target?` (خرید on-behalf) از `LoadJobContext(target)` access-check می‌شود — ۴۰۳ بدون دسترسی. پاسخ مثل `renewal`. |
| GET | `/api/plan/renewals` | `?username?&sort?` | `PlanController.Renewals` | Y + policy **Admin** | گزارش تمدیدها (Docs/30 بخش ۴): حداکثر ۲۰۰ ردیف newest-first؛ `sort` ∈ `created` (پیش‌فرض، و برای کلید ناشناخته) / `connections` / `days` / `traffic` / `bandwidth` / `price`؛ `NULL` (نامحدود) در مرتب‌سازی بزرگ‌ترین مقدار. ردیف: `id/username/connections/days/trafficBytes` (بایت) `/bandwidth/price?` (debit؛ null = بدون debit) `/created/createdTitle`. wildcardهای LIKE در `username` escape می‌شوند. |
| POST | `/api/billing/pay` | body `PayRequest {Value, Target?}` | `BillingController.Pay` | Y | صدور فاکتور TopUp (کد فاکتور برمی‌گرداند؛ bounds ۱..۱۰۰٬۰۰۰). فقط معلق‌های TopUp قبلی را لغو می‌کند — فاکتور معلقِ خرید دست‌نخورده می‌ماند (Docs/34 D5). |
| GET | `/api/billing/get-invoice` | `?code` (int) `&target?` | `BillingController.GetInvoice` | Y | مدل کامل فاکتور: `code, kind, status, totalPrice, walletDeduction, payable, walletBalance, allowWallet, hasReceipt, items[], cardInfo[]`. آیتم «تسویه بدهی قبلی» وقتی `payable > totalPrice` (Docs/34 D6). |
| POST | `/api/billing/register-receipt` | multipart: `code, target?, file XOR text` | `BillingController.RegisterReceipt` | Y | ثبت رسید (تصویر یا متن) → `Verifying`؛ برای فاکتور Plan، اجرای Renewal. اولین endpoint مولتی‌پارت (سقف درخواست ۳MB؛ فرمت‌های jpg/jpeg/png/webp). |
| POST | `/api/billing/settle-wallet` | body `SettleWalletRequest {Code, Target?}` | `BillingController.SettleWallet` | Y | تسویه فاکتور Plan از کیف پول (فقط با موجودی کافی؛ انتقال اتمیک `Pending→Canceled` و پس از موفقیت `Canceled→Completed` — Docs/34 D4). |
| GET | `/api/billing/receipts` | `?status=&page=1` | `BillingController.GetReceipts` | Y + policy **Admin** | صف رسید ادمین (Docs/15 فاز بررسی، D8): فقط فاکتورهای دارای رسید، قدیمی‌اول، ۲۰ ردیف/صفحه؛ `status` = مقدار `BalanceStatus` (پیش‌فرض ۴ = بررسی‌نشده) یا `all`؛ هر ردیف `balance` شمرده‌شده‌ی پرداخت‌کننده را دارد و تصویر در آن نیست (`hasImage`). |
| GET | `/api/billing/receipt-image` | `?code` | `BillingController.GetReceiptImage` | Y + policy **Admin** | بایت‌های تصویر رسید با content-type استخراج‌شده از magic bytes (JPEG/PNG/WEBP) — پاسخ فایل، بدون پاکت `ApiResult`. |
| POST | `/api/billing/approve-receipt` | body `{Code}` | `BillingController.ApproveReceipt` | Y + policy **Admin** | `Verifying→Completed` روی فاکتور و ردیف اعتبار؛ خریدهای باطل‌شده قدیمی‌اول برمی‌گردند (D6) و اکانت‌های مسدود باز می‌شوند؛ فقط History، بدون پیام (D13). رد: فاکتور ناموجود، بدون رسید، یا قبلاً بررسی‌شده. |
| POST | `/api/billing/reject-receipt` | body `{Code}` | `BillingController.RejectReceipt` | Y + policy **Admin** | `Verifying→Failed` + آبشار بدهی (D1–D7): جدیدترین خریدهای `Completed` تا پوشش کسریِ موجودی سخت‌گیرانه باطل (`Rejected`) و اکانت‌های `Active`شان `Blocked`؛ سنکرون Radius بعد از commit و best-effort؛ اطلاع social-first/ایمیل (D9). پیام موفقیت تعداد خریدهای باطل و اکانت‌های مسدود را دارد. |
| POST | `/api/wallet/adjust` | body `WalletAdjustRequest {Target?, Direction, Amount, Description}` | `WalletController.Adjust` | Y + policy **Admin** | تراکنش شفاف ادمین (Docs/20 D5/فاز ۳): ردیف Completed با `ActorId` + اجرای قاعده آستانه؛ اعتبار (Credit) خریدهای باطل‌شده را هم قدیمی‌اول برمی‌گرداند (Docs/15 D6)؛ `Direction` ∈ {1=Credit, -1=Debit}، `Amount>0`، توضیح اجباری (≤۱۲۷). |
| GET | `/api/wallet/history` | `?target?&page=1` | `WalletController.GetHistory` | Y | تاریخچه کیف پول target با صفحه‌بندی سمت سرور (۲۰ ردیف، newest-first؛ پاکت `PagedResult {page,pageSize,totalCount,totalPages,items[]}`)؛ فقط خودِ صاحب حساب مستقل یا ادمین — مدیر ۴۰۳. |
| GET | `/api/user/list` | `?search?&page=1` | `UserController.GetList` | Y + policy **Manager** | لیست صفحه‌بندی‌شده کاربران (مدیر → فقط زیر دست‌ها شامل غیرفعال‌ها؛ ادمین → همه) با خلاصه‌ی آخرین پلن از `PlanState` (یک ردیف per اکانت). ردیف: `username/name/surname/email/mobile/isEmailValid/isMobileValid/type/canRenew/canCreateAccount/status/owner/created/createdTitle/accounts[]`; **`balance` فقط برای ادمین** (خواندن دسته‌ای `GetBalances` با قاعده‌ی ردیف‌شمارا؛ کلید برای مدیر و کاربرِ بدون ردیف کیف اصلاً در payload نیست — IDEAS 5 D2). هر اکانت: `id/username/realmId/realmName/status/created` + **`hasPlan`** (false تا اولین خرید) + `simultaneousUser/expirationDate/trafficLimit/trafficLeft/trafficUsed` (**بایت** — واحد نمایش سمت کلاینت، Docs/24 D8) + `timeLimitInDays` (null = زمان‌نامحدود) + `rateLimitInMeg` + `rateLimitBurstInMeg` (Docs/37 — null = بی-burst؛ فعلاً رندر ندارد) + `lastConnectTime`. |
| POST | `/api/user/create` | body `CreateUserModel` | `UserController.Create` | Y + policy **Manager** | ساخت کاربر (Docs/20 فاز ۴؛ نوع‌ها Docs/40): مدیر → همیشه `Owner=self`/`Type=Dependent` (انتخاب type/owner → رد)؛ ادمین → `Type` (پیش‌فرض Customer؛ Admin → رد) و `Owner` (مدیر فعال — owner بدون type صریح ⇒ Dependent، owner با type غیر-Dependent → رد)؛ پسورد اولیه الزامی؛ تکراری → 409. **IDEAS 5 D9**: کش target-area **عمل‌کننده** بی‌اعتبار می‌شود تا endpointهای `?target=` زیر دستِ تازه‌ساخته را در همان نشست بپذیرند. |
| POST | `/api/user/set-password` | body `{Target, Password}` | `UserController.SetPassword` | Y + policy **Manager** | بازنشانی پسورد (مدیر → زیر دست خودش؛ ادمین → هرکس بجز خودش). |
| POST | `/api/user/set-type` | body `SetTypeRequest {Target, Type}` | `UserController.SetType` | Y + policy **Manager** | Docs/40: تغییر ارزش نردبان (جایگزین set-role + set-self-service) — ادمین: هرکس جز خودش و هر مقداری جز Admin؛ ارتقای غیر-Dependent `Owner` را اتمیک خالی می‌کند؛ مدیر: فقط ارتقای زیر دست خودش به Customer/AccountCreator (detach). تنزل مدیرِ دارای زیر دست فعال → 400 (گارد §3 حفظ شد). |
| POST | `/api/user/set-owner` | body `{Target, Owner?}` | `UserController.SetOwner` | Y + policy **Admin** | attach (به مدیر فعال، بدون چرخه) / detach (`Owner=null`) + بی‌اعتبارسازی کش دسترسی مالک‌ها. Docs/40 D2: هدف باید `Dependent` باشد (وابستهٔ بی‌مالک مجاز می‌ماند). |
| POST | `/api/user/set-group` | body `SetGroupRequest {Target, GroupId}` | `UserController.SetGroup` | Y + policy **Admin** | گروه قیمت کاربر (Docs/28): ادمین هدف را غیر ادمین می‌کند؛ `GroupId` باید گروه موجود باشد؛ History روی هدف نوشته می‌شود. |
| GET | `/api/user-group/list` | — | `UserGroupController.GetList` | Y + policy **Admin** | کاتالوگ گروه‌های کاربری: `id/code/title/threshold/isSystem/created/createdTitle`. |
| POST | `/api/user-group/save` | body `SaveUserGroupModel {Id?, Code?, Title?, Threshold?}` | `UserGroupController.Save` | Y + policy **Admin** | ساخت (کد `^[a-z][a-z0-9-]{0,31}$` یکتا، عنوان ≤۵۰) یا ویرایش عنوان/آستانه (کد تغییر نمی‌کند). `Threshold` null یا ≤ ۰. |
| POST | `/api/user-group/delete` | body `DeleteUserGroupRequest {Id}` | `UserGroupController.Delete` | Y + policy **Admin** | گروه `website` و گروهِ دارای عضو حذف نمی‌شوند. |
| GET | `/api/pricing-plan/list` | — | `PricingPlanController.GetList` | Y + policy **Admin** | کاتالوگ پلن‌های خرید (Docs/33): همهٔ پلن‌ها (غیرفعال هم) با `groupCode/groupTitle`، `calculatorCode`، جفت‌های محور (ترافیک **بایت** روی wire)، `realmIds` (خالی = همهٔ قلمروها)، `isSystem` (پلن `website`)، `createdTitle`. |
| POST | `/api/pricing-plan/save` | body `SavePricingPlanModel {Id?, GroupId?, Name?, Title, Description, CalculatorCode, Active, جفت‌های محور, RealmIds?}` | `PricingPlanController.Save` | Y + policy **Admin** | ساخت (`Name` `^[a-z][a-z0-9-]{0,31}$` یکتا در گروه + `GroupId` موجود) یا ویرایش عنوان/توضیح/اسکریپت/`Active`/محورها — **نام و گروه فقط هنگام ساخت**. اسکریپت هنگام ذخیره با کامپایل یک‌بارهٔ بدون کش اعتبارسنجی می‌شود (`ValidateScript`، Docs/29؛ تا restart اعمال نمی‌شود)؛ جفت‌های محور باید کامل/مضرب/در کرانهٔ ستون باشند و حداقل یک محور ست شود؛ `realmIds` باید همه موجود باشند؛ **گارد «یک پلن فعال در گروه» عمداً نیست** (Docs/33 D2 — انتخاب از مشتری با picker کارت Docs/34 می‌آید). ذخیره + جایگزینی کامل قلمروها در یک تراکنش. |
| POST | `/api/pricing-plan/delete` | body `DeletePricingPlanRequest {Id}` | `PricingPlanController.Delete` | Y + policy **Admin** | پلن `website`، پلنِ نقل‌قول‌شده در فاکتور (→ «غیرفعال کنید») و ناشناخته رد می‌شوند؛ سطرهای قلمرو داخل همان تراکنش پاک می‌شوند (Docs/33 D6). |
| POST | `/api/pricing-plan/test` | body `TestPricingPlanModel {CalculatorCode, GroupId, PlanId?, Users?, Days?, TrafficBytes?, Bandwidth?, StateUsers?, StateDays?, StateTrafficBytes?, StateBandwidth?}` | `PricingPlanController.Test` | Y + policy **Admin** | تستر محاسبه‌گر ویرایشگر پلن (Docs/33 D10): اسکریپتِ **پیش‌نویس textarea** با کامپایل یک‌بارهٔ **بدون کش** (`TestScript` — کش per-plan و قاعدهٔ restart دست‌نخورده) با ورودی ادمین اجرا و کل `PlanQuote` با همان چک‌های قرارداد `EnsureValid` مسیر خرید برگردانده می‌شود (شامل `bandwidthBurst` — null یعنی بی-burst، Docs/37؛ فرانت ردیف burst تستر را با «بدون burst» نشان می‌دهد)؛ `GroupCode` از `GroupId` resolve می‌شود؛ ترافیک **بایت** روی wire (خالی = null)؛ `PlanId` ردیف در ویرایش و ۰ در ساخت. |
| POST | `/api/user/set-status` | body `{Target, Status}` (`PanelUserStatus`: 0/2) | `UserController.SetStatus` | Y + policy **Manager** | وضعیت سطح کاربر (Docs/22 D12؛ ادمین: هرکس بجز خودش — D9): 2=بلاک لاگین. آبشار فقط روی اکانت‌های `Active` (→ `Deactivated`) و برگشت فقط `Deactivated → Active` — Suspended/Blocked دست‌نخورده (Docs/15 فاز بررسی) و اکانت با خریدِ ردشده در فعال‌سازی رد می‌شود؛ sync فوری best-effort فقط روی اکانت‌های تغییرکرده؛ تغییرات درگیر `Deactivated` کش target-area را بی‌اعتبار می‌کند. |
| POST | `/api/user/set-account-status` | body `{AccountId, Status}` (`VpnAccountStatus`: 0/1/2) | `UserController.SetAccountStatus` | Y + policy **Manager** | وضعیت سطح اکانت VPN (Docs/22 D12): تعلیق/فعال‌سازی per-account، مستقل از وضعیت پنل کاربر. `Status = 3 (Blocked)` همیشه رد می‌شود و `Active` روی اکانت با خریدِ ردشده (بدهی) رد می‌شود — `Blocked` فقط از طریق تسویه بدهی عوض می‌شود (Docs/15 D4). |
| GET | `/api/server/list` | — | `ServerController.GetList` | Y + policy **Admin** | لیست سرورها (Docs/20 فاز ۵/D8): فقط فیلدهای اسکالر + `hasConfig` + `transport` (نام transport کانفیگ ذخیره‌شده، `Direct` وقتی کانفیگ نیست — D8) + نام realm — کانفیگ ذخیره‌شده هرگز در پاسخ نیست. `capacityBytes` روی wire به بایت است (Docs/24 D2). |
| GET | `/api/server/config?id=` | query `id` | `ServerController.Config` | Y + policy **Admin** | مودال کانفیگ (Docs/20 D2–D3، D5): `hasConfig`، `hasSshKey` و `config` به‌صورت **ماسک‌شده** — چهار راز (`sshConfig.password/passPhrase`، `webApiConfig.password`، `databaseInfo.connectionString`) با نشان `••••••` و بدون کلید خصوصی (نه حتی `null`). `config` تهی وقتی چیزی ذخیره نشده یا فایل ناخواناست (`hasConfig` این دو را جدا می‌کند — D6)؛ `Cache-Control: no-store`؛ `id` ارسال نشده → 400. |
| POST | `/api/server/create` | body `SaveServerModel` | `ServerController.Create` | Y + policy **Admin** | ساخت سرور فعال؛ اعتبارسنجی IPv4/طول نام و دامنه (≤۱۵)/ظرفیت ترافیک به بایت (`capacityBytes` در بازه‌ی ۱ .. ۱ PiB — Docs/24 D4؛ فرم ادمین گیگابایت را به بایت تبدیل می‌کند)/OS معتبر/بیت‌های شناخته‌شده‌ی `Features`/realm موجود؛ وقتی `config` آمده، قاعده‌های کانال (Docs/25 §4.6): در `SshTunnel` کاربر SSH، کلید آپلودشده (با هدر OpenSSH) و پین `SHA256:` الزامی؛ پورت SSH 1..65535 در هر دو transport؛ سرور با بیت `Xui` یا `UserManager` پیکربندی وب و اعتبار API لازم دارد؛ در تانل `WebApiConfig.HostName` باید `127.0.0.1` باشد (x-ui: با پورت و بدون SSL)؛ تکرار IP یا نام یا دامنه → 409. **کلید خصوصی هرگز داخل `config` نیست (Docs/20 D5):** `sshConfig.privateKey` غیر null → 400؛ کلید با فیلد جداگانه‌ی `sshKey` کنار کانفیگ می‌آید (فقط همراه `config`)، متن OpenSSH حداکثر ۶۴ KB. نشان ماسک در `config` چیز ذخیره‌شده‌ای ندارد → null. ردیف اول ذخیره می‌شود (id)، بعد فایل‌های `<id>.config` / `<id>.key` (Docs/20 D7). |
| POST | `/api/server/update` | body `SaveServerModel` با `Id>0` | `ServerController.Update` | Y + policy **Admin** | به‌روزرسانی کامل فیلدهای اسکالر؛ `config` تهی → فایل‌های کانفیگ موجود دست‌نخورده می‌مانند (نوشتن بدون خواندن)؛ ارسال config → ادغام روی کانفیگ ذخیره‌شده (Docs/20 D3): نشان ماسک راز ذخیره‌شده را نگه می‌دارد، مقدار دیگر جایگزین می‌شود، کلید حذف‌شده یا `null` پاک می‌کند؛ `sshKey` ارسال‌شده کلید ذخیره‌شده را جایگزین می‌کند (خالی = حذف) و ندادنش نگهش می‌دارد؛ کلید داخل `config` → 400. قاعده‌های کانال روی نتیجه‌ی ادغام‌شده اجرا می‌شوند (ردیف قبل از اعتبارسنجی خوانده می‌شود). تغییر `realmId` فقط وقتی قلمرو مبدأ اکانت VPN غیرِ `Deactivated` ندارد؛ سرور فعالِ قلمرو مقصد نباید نوع مدیریت کاربر دیگری (User Manager / RadiusDesk / x-ui) داشته باشد. |
| POST | `/api/server/set-config` | body `{Id, Config}` | `ServerController.SetConfig` | Y + policy **Admin** | ذخیره‌ی مودال کانفیگ (Docs/20 D3): کل کانفیگ یک ردیف موجود؛ ادغام ماسک مثل `update`؛ کلید ذخیره‌شده همیشه سر جایش می‌ماند (مودال کانفیگ به کلید دست نمی‌زند)؛ قاعده‌های کانال روی نتیجه‌ی ادغام‌شده؛ `config` تهی → 400 «کانفیگ ارسالی الزامی است!»، کلید داخل `config` → 400، ردیف ناشناخته → 400. |
| POST | `/api/server/set-ssh-key` | body `{Id, PrivateKey}` | `ServerController.SetSshKey` | Y + policy **Admin** | کانال کلید (Docs/20 D5): متن کلید OpenSSH که مرورگر از فایل خوانده (حداکثر ۶۴ KB) → `<id>.key`؛ null/خالی → حذف فایل — روی ردیف `SshTunnel` رد می‌شود («ابتدا نحوه‌ی اتصال را تغییر دهید»). کلید می‌تواند قبل از کانفیگ آپلود شود (ردیف بدون کانفیگ) و `set-config` بعدی آن را پیدا می‌کند. |
| GET | `/api/realm/list` | — | `RealmController.GetList` | Y + policy **Admin** | همه قلمروها، غیرفعال هم. `capacityOverrideBytes` به بایت: null = جمع سرورها، 0 = بسته برای خرید، مقدار مثبت = جایگزینی مطلق آن جمع. |
| POST | `/api/realm/save` | body `SaveRealmModel` (`Id=0` ساخت) | `RealmController.Save` | Y + policy **Admin** | ساخت/ویرایش `Name` (≤۱۵، یکتا)، `Title` (≤۵۰، خالی = null)، `IsActive`، `CapacityOverrideBytes` (منفی رد، بالای ۱ PiB رد). یکتایی روی نام و روی متن نمایشی مشتری (`DisplayTitle`). `LastTrafficSync` دست نمی‌خورد. |
| POST | `/api/server/set-active` | body `{Id, Active}` | `ServerController.SetActive` | Y + policy **Admin** | فعال/غیرفعال کردن سرور — toggle دوجهته (به‌جای `deactivate` تک‌جهته‌ی گام ۱۸ Docs/20؛ انحراف ثبت‌شده، هم‌ارز فاز ۴). |
| POST | `/api/server/test-connection` | body `TestServerConnectionModel` (یا فقط `{id}`) | `ServerController.TestConnection` | Y + policy **Admin** (+ گارد ادمین در Application) | تست اتصال (Docs/25 D9)، بدون ذخیره: پیکربندی فرم (اگر `config` آمده) وگرنه پیکربندی ذخیره‌شده‌ی `id`؛ نشان ماسک در `config` فرم یعنی راز ذخیره‌شده‌ی همان `id` (Docs/20 D3)، کلیدِ آپلودشده‌ی فرم در `sshKey` می‌آید و بر کلید ذخیره‌شده اولویت دارد (D5)؛ کلید داخل `config` → 400. پاسخ `ServerConnectionReport`: `passed`، `steps[]` (`step` = `tcp`/`host-key`/`auth`/`forward`/`service`، `passed`، `detail`)، `hostKeySha256` (اثر انگشت ارائه‌شده — برای ثبت وقتی پین خالی است)، `machineName`. توقف در اولین گام ناموفق؛ بدون کلید/پسورد/کوکی در پاسخ. |

> توجه: همه‌ی endpoint های `BillingController` دارای `[Authorize]` هستند و `LoadJobContext(target)` را صدا می‌زنند (چنداکانتی). `payment-callback` در فاز P2 حذف شد (درگاه پرداخت وجود ندارد). endpointهای `WalletController` (فاز ۳ پنل) همین الگو را دارند؛ `adjust` علاوه بر آن policy ادمین می‌خواهد. endpointهای `UserController` (فاز ۴ پنل) عمداً target را از `LoadJobContext(target)` عبور نمی‌دهند — رابطه actor→target در application زنده از دیتابیس اعتبارسنجی می‌شود (زیر دستِ تازه‌ساخته در همان نشست قابل مدیریت است). endpointهای `ServerController` (فاز ۵ پنل) همگی policy ادمین دارند و `LoadJobContext()` بدون target صدا می‌زنند؛ نقش ادمین علاوه بر policy در عمق application هم چک می‌شود.

## Request DTOs

همه‌ی DTOهای binding درخواست در `Backend/Portal/Requests/` (namespace `PhotonBypass.Portal.Requests`؛ ۲۱ فایل، یک کلاس در هر فایل، suffix `*Request`). قاعده: DTOای که اکشن کنترلر آن را bind می‌کند و به primitive باز می‌کند — و هرگز به‌صورت object به Application پاس نمی‌شود — اینجا می‌نشیند و هرگز داخل فایل کنترلر تعریف نمی‌شود؛ payloadای که application به‌صورت object می‌گیرد در `Application/<Area>/Model/*Model.cs` می‌ماند.

| DTO | Used by | Fields |
|---|---|---|
| `TokenRequest` | `/auth/token` | `Username`, `Password` |
| `ResetPasswordRequest` | `/auth/forget-pass` | `EmailMobile` |
| `ChangePasswordRequest` | `/auth/reset-pass`, `/account/change-pass` | `Token` (کد/پسورد قدیم), `Password` |
| `ChangeOvpnRequest` | `/vpn/change-ovpn` | `AccountId`, `Target?`, `Token` (پسورد اکانت), `Password?` (x-ui آن را نادیده می‌گیرد) |
| `CloseConnectionRequest` | `/connection/close-con` | `AccountId`, `Target?`, `Server`, `SessionId` |
| `HistoryRequest` | `/account/history`، `/account/history/all` (query) | `From`, `To` |
| `RenewalRequest` | `/plan/estimate`, `/plan/renewal` | `AccountId?` (estimate بدون اکانت = خرید اول), `RealmId?` (دوباره‌انتخاب stale؛ روی estimate بدون اکانت الزامی), `Target?` (فقط estimate بدون اکانت), `SimultaneousUserCount?`, `Days?`, `Gigabytes?`, `Bandwidth?` (Mbps), `PlanId?` — فقط محورهای محدودشدهٔ پلن لازم‌اند (Docs/29/32). روی `/plan/renewal` هدفِ خرید خودِ اکانت است و پرداخت‌کننده از owner آن مشتق می‌شود |
| `NewAccountRequest` | `/plan/new-account` | `Username?`, `Target?` (on-behalf؛ از `LoadJobContext(target)` access-check می‌شود), `RealmId`, `SimultaneousUserCount?`, `Days?`, `Gigabytes?`, `Bandwidth?`, `PlanId?` |
| `SetPasswordRequest` | `/user/set-password` | `Target`, `Password` |
| `SetTypeRequest` | `/user/set-type` | `Target`, `Type` |
| `SetOwnerRequest` | `/user/set-owner` | `Target`, `Owner` |
| `SetGroupRequest` | `/user/set-group` | `Target`, `GroupId` |
| `DeleteUserGroupRequest` | `/user-group/delete` | `Id` |
| `DeletePricingPlanRequest` | `/pricing-plan/delete` | `Id` |
| `SetStatusRequest` | `/user/set-status` | `Target`, `Status` |
| `SetAccountStatusRequest` | `/user/set-account-status` | `AccountId`, `Status` |
| `WalletAdjustRequest` | `/wallet/adjust` | `Target`, `Direction`, `Amount`, `Description` |
| `PayRequest` | `/billing/pay` | `Value`, `Target` |
| `SettleWalletRequest` | `/billing/settle-wallet` | `Code`, `Target` |
| `InvoiceCodeRequest` | `/billing/approve-receipt`, `/billing/reject-receipt` | `Code` |
| `ServerSetActiveRequest` | `/server/set-active` | `Id`, `Active` |

مدل‌هایی که به‌صورت object به application پاس می‌شوند (قرارداد application، نه DTOی binding):
- `RegisterModel` (`Domain/Account/Model/RegisterModel.cs`) — `extends EditUserModel`.
- `EditUserModel` (`Domain/Account/Model/FullUserModel.cs`) — `Firstname`, `Lastname`, `Email`, `Mobile` و …
- `CreateUserModel` (`Application/Account/Model/`) و مدل‌های `Application/Management/Model/`: `SaveServerModel`، `SetServerConfigModel`، `SetServerSshKeyModel`، `TestServerConnectionModel`، `SaveRealmModel`، مدل‌های گروه کاربر.

## Differences vs `Architecture/analyse.md`

مستند قدیمی `analyse.md` (نوشته‌شده قبل از پیاده‌سازی نهایی) با پیاده‌سازی فعلی این تفاوت‌ها را دارد:

| Topic | `analyse.md` | Current implementation |
|---|---|---|
| `/auth/logout` | GET موجود بود | حذف شده؛ فرانت با پاک کردن توکن لاگ‌اوت می‌کند (مسیر `logout` به `LoginComponent` می‌رود). |
| `/auth/forget-pass` request | `{ emailMobile }` | body `ResetPasswordRequest` با فیلد `EmailMobile` (یکسان). |
| `/connection/close-con` | بدون فیلد سرور | اکنون `Server` + `SessionId` (`CloseConnectionRequest`). |
| `/billing/*` | در analyse نبود | اضافه شده: `pay`, `get-invoice`, `register-receipt`, `settle-wallet` (`payment-callback` حذف شد). |
| `/plan/renewal` request | شامل `type`/`value` | اکنون `Days`/`Gigabytes`/`SimultaneousUserCount` (`RenewalRequest`). |

## Request topology

```mermaid
flowchart LR
    C[Client / Frontend] -->|HTTPS| PRX[Angular proxy /api -> :5226]
    PRX --> MW[ExceptionHandlingMiddleware]
    MW --> AUTH[UseAuthentication - JWT Bearer]
    AUTH --> AUTHZ[UseAuthorization]
    AUTHZ --> CTL[Controller : ResultHandlerController]
    CTL -->|LoadJobContext| ACC[IAccessService + IJobContext]
    CTL --> APP[Application use-case]
    APP --> REPO[Repositories]
    REPO --> DB[(Local MSSQL)]
    APP --> RAD[Radius dispatchers]
    RAD --> EXT[(rad-db / rad-api / Mikrotik SSH)]
    CTL -->|ApiResult| MW --> C
```
