# ۳۲ — مدیریت پیام خطاها: مدل دومرحله‌ای و اصلاح wire قرارداد

> **English summary**: Decision record of 2026-12-04 for error-message management (root `TODO.md`, «مدیریت پیام خطاها»). The two-level error model already existed in the backend — business = `UserException` (Persian user-safe `UserMessage`, optional `HttpCode`, technical detail only in `detail`/inner) and system = every other exception (500 + fixed «خطای غیرمنتظره‌ای رخ داده است!» + `Log.Error`) — but the two response transports disagreed on the wire: in-band `ApiResult` answers (login 401, captcha 428) serialize camelCase through MVC, while the exception middleware serialized the body with raw `JsonSerializer` (PascalCase `{"Code":400,"Message":"…"}`), and the frontend only reads camelCase (`http-client.errorHandler`: `error.error.code/.message`) — so every business message on the exception path was swallowed into the generic «خطا در تبادل داده.». **D1** — two levels only, no admin-error class (route policy owns the audience). **D2** — both transports stay and now serialize identically (camelCase; the middleware resolves MVC's `JsonOptions` from `RequestServices`, `JsonSerializerDefaults.Web` fallback); a message-less 429 rate-limit rejection gets a dedicated friendly frontend text. **D3** — dev/prod split unchanged (`Developer` = `ex.ToString()` in the body in Development only, never rendered by the UI). **D4** — log level follows the exception class (`UserException` → `Log.Warning`, system → `Log.Error`), replacing the misleading `Code == 400` test that misclassified 403/409 business errors as `Log.Error`. The dead `ApiResult.MessageMethod` is removed from the backend contract (the frontend enum stays a local display option).

**وضعیت:** پیاده‌شده، ۲۰۲۶-۱۲-۰۴. میدلور + تست‌های واحد + فرانت (۴۲۹ و specها) + مستندات در همان تغییر (§۵–§۸).

---

## ۱. مسئله

ثبت‌نام با نام کاربری تکراری به کاربر «خطا در تبادل داده.» نشان می‌داد، در حالی که بک‌اند `UserException` فارسی و دقیق («این نام کاربری قبلا استفاده شده است!») پرتاب می‌کرد. ریشه: دو کانال انتقال با دو شکل wire متفاوت —

| کانال | وضعیت HTTP | سریال‌سازی | نمایش پیام |
|---|---|---|---|
| in-band (کنترلر `ApiResult` برمی‌گرداند: لاگین 401، کپچا 428، چک‌های فیلد خالی) | 200 | MVC `AddControllers()` → camelCase | ✅ تنها کانالی که پیامش نمایش داده می‌شد |
| exception (`UserException` → `ExceptionHandlingMiddleware` → 4xx/5xx) | 4xx/5xx | `JsonSerializer.Serialize` خام → PascalCase | ❌ فرانت فقط camelCase می‌خواند → «خطا در تبادل داده.» |

به‌علاوه سه بهداشت مرتبط: `ApiResult.MessageMethod` هرگز از سمت بک‌اند ست نمی‌شد (prop مرده؛ فرانت هم فیلد `method` را می‌خواند نه `messageMethod` — mismatch اسمی)؛ ردِ 429 از rate-limiter بدنه‌ی خالی داشت و به همان «خطا در تبادل داده.» می‌رسید؛ سطح لاگ روی `Code == 400` کلید می‌خورد و خطاهای business 403/409 را به‌عنوان `Log.Error` طبقه‌بندی می‌کرد.

## ۲. تصمیم‌ها

- **D1 — فقط دو سطح.** business = `UserException` (پیام فارسی امن برای کاربر در آرگومان اول؛ جزئیات فنی همیشه در `detail` یا inner؛ `HttpCode ?? 400`). system = هر استثنای دیگر (500 + پیام ثابت عمومی + `Log.Error`). کلاس «خطای ادمین» ساخته نمی‌شود — مخاطب را policy مسیر تعیین می‌کند (~۱۰۱ از ۲۳۰ سایت پرتاب پشت policyهای Manager/Admin هستند؛ خطاهای SSH/tunnel و PriceCalculator کاربر-قابل‌دسترس‌اند و باید امن بمانند).
- **D2 — هر دو کانال می‌مانند، wire یکسان می‌شود.** کانال in-band قرارداد خود را نگه می‌دارد (لاگین 401 و کپچا 428 روی HTTP 200 — فرانت `result.code` را چک می‌کند)؛ مسیر exception وضعیت HTTP واقعی 4xx/5xx برمی‌گرداند. هر دو **یکسان** سریال می‌شوند: میدلور `JsonOptions` را از `context.RequestServices` می‌گیرد (همان‌جا که `IJobContext` را می‌گیرد) و با `options?.SerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web)` سریال می‌کند — casing تضمین‌شده همسان پاسخ کنترلرها؛ هاست بدون MVC (تست واحد Moq) به fallback camelCase می‌رسد. پیام‌های business مسیر exception حالا واقعاً نمایش داده می‌شوند (تغییر رفتار کاربر-قابل‌مشاهده، عمدی).
- **D3 — تفکیک dev/prod دست‌نخورده.** `ExceptionHandlingMiddlewareInDevelopment` فقط در Development `Developer = ex.ToString()` (پیام + stack + زنجیره‌ی inner) را به body اضافه می‌کند؛ UI هرگز `developer` را رندر نمی‌کند.
- **D4 — سطح لاگ از کلاس استثنا.** `UserException` → `Log.Warning`، استثنای دیگر → `Log.Error` (به‌جای `Code == 400`). متن لاگ همچنان `ex.ToString()` کامل است و username عمل‌کننده را حمل می‌کند.

## ۳. قرارداد wire (هر دو کانال camelCase)

مسیر exception (پرتاب `UserException("این نام کاربری قبلا استفاده شده است!", "…", 409)`):

```json
HTTP/1.1 409 Conflict
Content-Type: application/json
{"code":409,"message":"این نام کاربری قبلا استفاده شده است!","developer":null}
```

همین مسیر در Development فقط `developer` را پر می‌کند (`ex.ToString()`). استثنای غیر-business:

```json
HTTP/1.1 500 Internal Server Error
{"code":500,"message":"خطای غیرمنتظره‌ای رخ داده است!","developer":null}
```

کانال in-band (کنترلر، HTTP 200) از قبل همین شکل را داشت و دست نخورد. فرانت `errorHandler` روی مسیر exception همان `error.error.code/.message` را می‌خواند؛ ۴۲۹ بدون پیام (رد rate-limiter با بدنه‌ی خالی) متن اختصاصی می‌گیرد (§۴).

## ۴. پیاده‌سازی

| قطعه | تغییر |
|---|---|
| `ExceptionHandlingMiddleware.Invoke` | حل `JsonOptions` از `RequestServices` + سریال با آن (fallback `JsonSerializerDefaults.Web`)؛ شرط لاگ `ex is UserException` |
| `ExceptionHandlingMiddlewareInDevelopment` | بدون تغییر (D3) |
| `ApiResult` / `MessageMethod` | حذف prop مرده و enum از بک‌اند؛ enum `MessageMethod` و `result.method` فرانت به‌عنوان گزینه‌ی display محلی ماندند (شاخه‌ی unimplemented دیالوگ، جدا و خارج از دامنه) |
| سایت‌های کپی | `AuthController.Login`، `PlanApplication.Renewal`/`NewAccount` (خطوط کپی `MessageMethod = …`) حذف شدند |
| `http-client.ts` | `fallbackMessageKey`: transport → `api.error-transport`، 429 بدون پیام → `api.error-rate-limit`، بقیه → `api.error` |
| `texts/api.json` | `error-rate-limit` = «تعداد درخواست‌ها بیش از حد مجاز است؛ کمی صبر کنید.» |

**موجودی گشته‌ها (جلسه‌ی برنامه‌ریزی، بازبینی امنیتی):** ۲۳۰ سایت پرتاب `UserException` — ~۱۰۱ پشت policyهای Manager/Admin، ۱۳۹ قابل‌دسترس کاربر. آرگومان اول در همه فارسی/امن برای کاربر است؛ جزئیات فنی همیشه در `detail` یا inner (تنها استفاده‌ی سازنده‌ی دربرگیرنده: `ConnectionApplication` — فارسی در `UserMessage`، انگلیسی در inner). رفع casing هیچ نشت فنی تازه‌ای نمی‌سازد.

## ۵. اثر بر اسناد دیگر

- **Docs/08**: §Base controller & result contract و §Exception middleware به‌روز شدند (wire camelCase، مدل دومرحله‌ای، حذف `MessageMethod`).
- **AGENTS.md**: ردیف Index برای Docs/32 + بسط ردیف «Throw a user-facing error».
- **Docs/00**: ردیف ۳۲.
- **Docs/18 §4**: بخش Docs/32 با ردیف‌های تست (§۷).
- **root `TODO.md`**: خط «مدیریت پیام خطاها» حذف شد.

## ۶. موارد عمداً دست‌نخورده

- کانال in-band (لاگین 401 خنثی، کپچا 428 روی HTTP 200) و redirect لاگین روی 401 مسیر exception — `checkLoginUser` روی همه‌ی فراخوانی‌های get/post/job/call ضربه می‌زند اما نه روی `authorization()` (لاگین)، پس حلقه‌ی logout ایجاد نمی‌شود.
- escaper پیش‌فرض `JsonSerializer` نویسه‌های فارسی را `\uXXXX` می‌نویسد؛ `JSON.parse` فرانت بی‌مشکل parse می‌کند — عمداً «رفع» نشد.
- شاخه‌ی دیالوگ فرانت (`result.method`) و enum `MessageMethod` فرانت — گزینه‌ی display محلی، جدا از قرارداد بک‌اند.
- فرمت لاگ (Serilog) و متن آن.

## ۷. آزمون‌ها

| تست | می‌پوشاند |
|---|---|
| `ExceptionHandlingMiddlewareTests.Invoke_*` (۷ تست) | همان رفتارهای قبلی، اکنون با `AssertStream` روی گزینه‌های camelCase (`JsonSerializerDefaults.Web`) — قفل wire جدید |
| `ExceptionHandlingMiddlewareTests.Invoke_RegisteredJsonOptions_IsHonored` | `JsonOptions` ثبت‌شده در `RequestServices` (با naming policy متمایز) واقعاً استفاده می‌شود، نه fallback |
| `http-client.spec.ts`: «an exception-path 400 with a camelCase body keeps the code and the business message» | D2 روی مسیر خطای واقعی HTTP 400 — پیام business حفظ می‌شود |
| `http-client.spec.ts`: «an exception-path 500 with a camelCase body keeps the message» | پیام سیستم 500 (serverFatal) حفظ می‌شود |
| `http-client.spec.ts`: «a message-less 429 … reports the friendly rate-limit text» | بدنه‌ی خالی 429 → `api.error-rate-limit` |

تست‌های سناریوی HTTP تحت تأثیر نیستند (`ProgramLevelInitializer` با `PropertyNameCaseInsensitive = true` پارس می‌کند). کلاس تست میدلور بی‌تگ ماند (بدون پیش‌نیاز — قاعده‌ی `PrerequisiteTagTest`).

## ۸. باز

- هیچ.
