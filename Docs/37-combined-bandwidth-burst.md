# ۳۷ — پهنای باند ترکیبی (burst) + اصلاح دو باگ آداپتور Mikrotik

> **English summary**: Decision record of 2026-12-05 for idea 10 (combined bandwidth). A plan can now carry a **burst** rate above its base: **D1** — the base/burst pair travels through the calculator contract, the invoice quote snapshot and the `Renewal` column, always symmetric rx=tx (asymmetric download/upload stays unsupported). **D2** — the burst is decided **only by the calculator**: a `required int? BandwidthBurst` on `PlanQuote`, its value living in the plan's `CalculatorCode` — no column on `PricingPlan`, no picker input. **D3** — the leftover User Manager checks («multiple of 25 GB», «whole GB») and the hardcoded `2M` rate are removed; limitation/profile names are whole gigabytes with axis labels (`limit-traffic-{GB}GB`, `limit-speed-{burst}Mb-{base}Mb`, `profile[-tr{G}G][-ex{d}d][-sp[{burst}M]{base}M]-(as|fa)`). **D4** — speed and traffic stay separate limitations on the router (the existing many-to-many assignment); no combined row. **D5** — the config section of `SyncUserAndActive` runs behind `ResourceSynchronization.GetToken("user-manager-config:{id}")`: in-process, uncapped wait, its own key — the session-sync read token (`radius.Name`, Docs/27 §11) is never taken. **D6** — adapter constants: burst-threshold = base, burst-time = `20s` (the operator's `limit-speed-open-8to4` row in `Archive/limitation-14050913-example.rsc`). **D7** — server capacity (`GetPlanDemand`) keeps pricing the **base**; a burst is transient. **D8** — `PlanCalcInput.StateBandwidthBurst` joins the state twins. **D9** — the Simorgh seed values (side repo): traffic `null/null`, monthly **4/8** (open-8to4), bandwidth 8/16 static without burst. **D10** — this record is `Docs/37`. Two adapter bugs fixed with it: the 25-multiple check broke every settlement of a non-multiple plan right after the wallet CAS (the seeded 40G traffic plans were unsettleable on User Manager realms), and every speed limitation was created with a hardcoded 2M rate. The x-ui adapter is untouched — it never applied bandwidth.

**وضعیت:** پیاده‌شده، ۲۰۲۶-۱۲-۰۵ (شش کامیت: دو رفع باگ، قرارداد محاسبه‌گر + زنجیرهٔ mirror، snapshot/ستون/viewها، آداپتور + قفل، تستر فرانت، مستندات). ایده ۷ (first-auth) عمداً بیرون دامنه است و جلسهٔ بعدی روی همین `GetProfile`/نام‌گذاری سوار می‌شود.

---

## ۱. مسئله و باگ‌ها

پلن‌های «باندی» فروشنده فقط یک نرخ پایه اعمال می‌کنند؛ RouterOS User Manager از **burst** پشتیبانی می‌کند (نرخ بالاتر برای پنجرهٔ کوتاه) و اپراتور الگوی دلخواهش را از قبل روی روتر ساخته بود: `limit-speed-open-8to4` با base 4M / burst 8M / threshold 4M / time 20s و rx=tx متقارن. پلتفرم باید همین شکل را بازتولید کند.

همزمان دو باگ قدیمی در `UserManagerHelper` این تغییر را لازم می‌کرد:

1. **چک ۲۵ در سه نقطه** (`GetProfile`, `GetTrafficLimit`, `GetNameForUser`) — تسویهٔ هر پلنی که ترافیکش مضرب ۲۵ گیگ نبود، بعد از CAS کیف پول می‌شکست (`SettleWallet_RenewalFailure_RevertsToPending` همین را پین می‌کرد). بار عملیاتی مستقیم: پلن‌های ترافیکی seed سیمرغ پایهٔ 40G دارند و روی realmهای User Manager همین امروز غیرقابل تسویه‌اند.
2. **هاردکد 2M** — هر limitation سرعتی که آداپتور می‌ساخت، فارغ از `RateLimitInMeg`، rx/tx = 2M می‌گرفت.

بگ ۳ (کشف‌شده در بازبینی): `PricingPlanRepositoryTest.QuotePath` روی develop قرمز بود — ادعاهای seed ردیف «website» در `99dfbb8` (۱۴:۲۰) اضافه شدند و seed در `0cdfb4d` (۱۴:۲۴) حذف؛ لایهٔ Mssql از آن ساعت بازاجرا نشده بود. ریشهٔ شکست در همین تغییر ثبت و رفع شد: تست خودش ردیف را می‌سازد.

## ۲. تصمیم‌ها

- **D1 — جفت پایه/burst در کل زنجیره.** `PlanQuote.BandwidthBurst` → `Invoice.QuoteBandwidthBurst` (INT NULL) → `PurchaseLimits.Burst` → `Renewal.RateLimitBurstInMeg` (TINYINT NULL) → viewها و خواندهای overview. متقارن rx=tx؛ نامتقارن دانلود/آپلود همچنان پشتیبانی نمی‌شود (Docs/29 همان قاعده).
- **D2 — burst فقط در محاسبه‌گر.** محور `required int? BandwidthBurst` روی `PlanQuote` است؛ مقدارش در `CalculatorCode` پلن زندگی می‌کند. **بدون** ستون/فیلد روی `PricingPlan` (پایه/سقف مخصوص فرم‌اند؛ burst ورودی کاربر نیست — picker فقط پایه را مضرب می‌چیند)، بدون ورودی کاربر، بدون فیلد در `EstimateResult`. پس‌شرط `EnsureValid`: `null` یعنی بدون burst؛ اگر ست باشد باید پایه هم باشد و `پایه ≤ burst ≤ 255` (پیام مشترک «خروجی محاسبه‌گر پلن نامعتبر است!»). `PricingPlanRepositoryMoq`/`PlanChoiceModel`/فرم ادمین دست نمی‌خورند.
- **D3 — نام‌ها از گیگابایت صحیح، با برچسب محور (بازبینی ۲۰۲۶-۱۲-۰۸).** چک‌های «مضرب ۲۵» و «GB صحیح» حذف شدند. تقسیم صحیح بر ۱۰۲۴³ است، پس دو سهمیهٔ داخل یک گیگ روی یک نام می‌افتند. شکل فعلی: limitation ترافیک `limit-traffic-{gigabytes}GB`؛ limitation سرعت `limit-speed-{rate}Mb` و با burst `limit-speed-{burst}Mb-{rate}Mb` (پایه همیشه در نام است — وگرنه همه‌ی نرخ‌های بدون burst روی `limit-speed` یکی می‌شوند)؛ پروفایل `profile[-tr{gigabytes}G][-ex{days}d][-sp[{burst}M]{rate}M]-(fa|as)` که burst قبل از پایه می‌آید و دوقلوی assigned پسوند `-as` دارد. `name-for-users` گیگ را با حداکثر ۲ رقم اعشار نشان می‌دهد و سرعت را `{burst} mbit/s ({base} mbit/s download)` یا `{base} mbit/s`.
- **D4 — limitationها جدا می‌مانند.** سرعت و ترافیک دو limitation مستقل‌اند و assignment چند‌به‌چند موجود وصلشان می‌کند؛ ردیف ترکیبی traffic+speed ساخته نمی‌شود (ردیف دستی `limit-traffic-40G-16M` روی روترِ تست الگوی ما نیست).
- **D5 — قفل write-vs-write.** بخش CheckLimitations→CheckProfile→CheckLimitationAssignment درون `ResourceSynchronization.GetToken($"user-manager-config:{radius.Id}")` اجرا می‌شود — این سه گام check-then-save روی ردیف‌های مشترکِ بین اکانت‌هاست و دو تسویهٔ همزمان نباید جفت‌هایشان را درهم‌بریزند. **قید درون-پروسه‌ای**: قفل فقط یک process را صادقانه نگه می‌دارد؛ بین چند host پشیمانی ندارد (این پروژه تک-host منتشر می‌شود، Docs/19). wait بدون سقف (صف بی‌پایان عمدی — بن‌بست ندارد چون همهٔ گیرنده‌ها در همان async flow تمام می‌شوند) و **کلید جدا** از توکن خواندن `radius.Name` (Docs/27 §11: mutationها هرگز پشت خواندن ساعتی صف نشوند).
- **D6 — ثابت‌های آداپتور.** `burst-threshold = پایه` و `burst-time = 20s`، عین الگوی `limit-speed-open-8to4` در `Archive/limitation-14050913-example.rsc` (تطبیق خروجی واقعی روترِ تست در §۶). قابل‌تنظیم‌کردنشان عمداً بیرون دامنه است.
- **D7 — ظرفیت روی پایه می‌ماند.** `GetPlanDemand` و `CK`های ظرفیت (Docs/24 D9) پایه را می‌بینند؛ burst گذرا است و پنجره‌ی ۲۰ ثانیه‌ای آن بخشی از تقاضای پایدار نیست.
- **D8 — ورودی وضعیت.** `PlanCalcInput.StateBandwidthBurst` برای تقارن با `StateBandwidth` اضافه شد و `PlanPurchase` آن را از plan state می‌خواند — محاسبه‌گر پلن بعدی می‌تواند burst جاریِ اکانت را ببیند. ورودی burst از کاربر **وجود ندارد**.

> **Amended by [Docs/50](50-sequential-renewal.md) — D12 implemented 2026-12-23; D6 (`-u{n}` profile segment) implemented 2026-12-26:** D8's `StateBandwidthBurst` left the calculator input together with the other `State*` inputs; the D3 profile name is now `profile-u{n}[-tr{G}G][-ex{d}d][-sp[{burst}M]{base}M]-(as|fa)` (`-u0` = unlimited connections) and every profile sets `override-shared-users`. Profiles assigned before that release keep their old names and no override; the first-auth read-back falls back to the old name.
- **D9 — مقادیر seed سیمرغ** (repo جدا `panel-data`، ۲۰۲۶-۱۲-۰۴ با مالک): ترافیکی `BandwidthBurst = null`؛ ماهانه `Bandwidth = 4, BandwidthBurst = 8` (الگوی open-8to4، قیمت دست نمی‌خزد)؛ باندی ۸/۱۶ استاتیک بدون burst.
- **D10 — سند تصمیم:** همین فایل، `Docs/37`. شمارهٔ ۳۶ هنگام merge با develop به سند محورهای فرم تمدید (`Docs/36-renewal-axis-ui`) رسید.

## ۳. قرارداد و زنجیرهٔ داده

| سطح | میدان | نوع | معنای null |
|---|---|---|---|
| محاسبه‌گر | `PlanQuote.BandwidthBurst` | `int?` required | بدون burst |
| ورودی محاسبه‌گر | `PlanCalcInput.StateBandwidthBurst` | `int?` | وضعیت burst ندارد |
| فاکتور | `Invoice.QuoteBandwidthBurst` | INT NULL | بدون burst |
| تسویه | `PurchaseLimits.Burst` | `int?` | بدون burst |
| تمدید | `Renewal.RateLimitBurstInMeg` | TINYINT NULL | بدون burst |
| view/overview | `RateLimitBurstInMeg` (هر ۴ سطح `TotalPlanState`، `PlanState`، overview اکانت، ردیف کاربر ادمین) | — | بدون burst |

توکن legacy `u/d/g` در action توکن burst ندارد: فاکتورهای پیش از snapshot نقل‌قول (Docs/29) بدون burst تسویه می‌شوند. خواندن معمولی فاکتور (`ReadColumns`) ستون را برمی‌گرداند — حذفش از فهرست یعنی هر خواندن burst را بی‌صدا null می‌کند (تست real-DB همین را می‌پوشاند).

## ۴. آداپتور User Manager

`GetRateLimit(base, burst)`: نام `limit-speed-{base}Mb` یا با burst `limit-speed-{burst}Mb-{base}Mb`؛ مقادیر `rate-limit-rx/tx = {base}M`، با burst `rate-limit-burst-rx/tx = {burst}M`، `burst-threshold-rx/tx = {base}M`، `burst-time-rx/tx = 20s`. `GetProfile` نام را از `ProfileNameOf` می‌گیرد (`profile[-tr{G}G][-ex{days}d][-sp[{burst}M]{base}M]-(as|fa)`) و `name-for-users` با burst `{burst} mbit/s ({base} mbit/s download)` است. `LimitationModel` چهار فیلد threshold/time جدید دارد (POCO خود ما؛ mapper عمومی tik4net دست‌نخورده). مدل‌های UM همه POCO خود ما هستند و `ProfileLimitation.Limitation` ارجاع نام‌محور است — id روی RouterOS معنا ندارد.

**x-ui عمداً دست نمی‌خورد**: پهنای باند را اصلاً اعمال نمی‌کند (`XuiEncoding.BuildClient` فقط `total`/`expiry`/`limitIp`) و `RateLimitInMeg` هم امروز آداپتور x-ui نادیده می‌گیرد — burst صرفاً User Manager است.

## ۵. زنجیرهٔ mirror و انتشار

قاعدهٔ «دو mirror با هم» (Docs/29) با شکل جدید برمی‌گردد: `WebsitePlanCalculator.Source` و بلوک refresh گاردشده در `PricingPlan.sql` **هر دو** `BandwidthBurst = null` گرفتند و تست `WebsiteScript_SeedMirrorMatchesSource` (که literal SQL را به Source پین می‌کند) دست‌نخورده سبز ماند — literal واحد == Source یعنی طرح تک‌بلاکی.

گارد بلاک به «هر متن پیش از burst» گسترش یافت:

```sql
WHERE Name = 'website'
  AND (CalculatorCode LIKE N'%<فرمول هزارتومانی قدیمی>%'
       OR (CalculatorCode LIKE N'%<فرمول تومانی فعلی>%'
           AND CalculatorCode NOT LIKE N'%BandwidthBurst%'))
```

یک‌باره می‌ماند: متن burst هیچ‌کدام از دو قطعهٔ قدیمی را ندارد / شرط NOT بازوی دوم را می‌بندد؛ زنجیرهٔ **hezar→Toman→burst** در یک اجرای batch کامل می‌شود؛ و اسکریپت اپراتورِ دست‌کاری‌شدهٔ فراتر از هر دو قطعه دست نمی‌خورد (همان فلسفهٔ `f55000d`). قانون بازنشستگی: این بلاک و بلاک Docs/35 با هم، پس از یک release که هر DB یک‌بار بالا آمده باشد حذف می‌شوند (همسایهٔ آیتم بازِ Docs/35 §۸).

**ترتیب انتشار (حیاتی):** اسکریپت seed قدیمی روی بک‌اند جدید و اسکریپت جدید (شامل `BandwidthBurst`) روی بک‌اند قدیم هر دو compile-error (CS9035) ⇒ بک‌اند جدید + اجرای فایل‌های seed + restart در **یک پنجرهٔ نگهداری** (Docs/19 runbook)؛ `PlanCalculatorWarmup` پلن خراب را در boot نشان می‌دهد. اسکریپت‌های DB هر release باز-اجرا می‌شوند (idempotent) و ردیف‌های Renewal موجود burst=NULL → رفتار فعلی.

## ۶. آزمون‌ها

| تست | می‌پوشاند | لایه |
|---|---|---|
| `SyncUserActiveInactiveRemoveTest.NonMultipleTraffic_AndRealRate_CreateExactLimitations` | 40G (غیرمضرب ۲۵) تسویه می‌شود؛ limitation با rx/tx = 16M واقعی (باگ 2M)؛ نام‌ها `limit-traffic-40GB` / `limit-speed-16Mb` / `profile-tr40G-ex10d-sp16M-as` | VM |
| `SyncUserActiveInactiveRemoveTest.BurstRate_CreatesTheCombinedLimitation_AndAssignsItToTheProfile` | 4/8: limitation `limit-speed-8Mb-4Mb` با burst 8M/threshold 4M/time 20s، اتصال به `profile-ex30d-sp8M4M-as` | VM |
| `AccountRadiusTest.SyncUserAndActive_…` | نام‌های گیگابایتی limitation/profile/assignment روی فرمان‌های tik4net (`limit-traffic-25GB`، `profile-tr25G-ex120d-as`) | mock |
| `PriceCalculatorTest` (Theoryهای جدید + EchoScript + TestScript) | burst بدون پایه/کمتر از پایه/بیش از ۲۵۵ رد؛ burst ≥ پایه و ۲۵۵/۲۵۵ پذیرفته؛ `StateBandwidthBurst` به اسکریپت می‌رسد؛ mirror SQL==Source دست‌نخورده | mock |
| `PlanApplicationTest.Renewal_BurstPlan_…` + دو تسویهٔ نقل‌قولی | جریان کامل: picker پایه ۴ → quote 4/8 → فاکتور → renewal 4/8؛ legacy بدون burst | mock |
| `BillingP2Test.Invoice_QuoteSnapshot_RoundTrips` | ماندگاری `QuoteBandwidthBurst` در DB از مسیر `ReadColumns` | Mssql |
| `RenewalRepositoryTest.GetLatestByAccountIds_BurstRate_RoundTrips` / `AccountRepositoryTest.PlanState_BurstRate_…` | round-trip ستون و view (هر ۴ سطح) | Mssql |
| `PricingPlanRepositoryTest.QuotePath` (بازسازی) | ردیف «website» خودساخته — ریشهٔ شکست ازپیش‌موجود `0cdfb4d` | Mssql |
| `BillingApplicationTest.SettleWallet_RenewalFailure_RevertsToPending` (re-pin) | محرک شکست جدید: خطای sync پس از CAS (چک ۲۵ حذف شد) | mock |
| `plans.component.spec.ts` (تست burst) | ردیف burst تستر: عدد با ارقام فارسی، null «بدون burst» | فرانت |

لایهٔ Mssql و VM در همین تغییر سبز شدند (۵۱/۵۱ و ۴/۴؛ مقادیر burst روی روترِ تست با `/user-manager limitation print` تأیید شد — burst 8M/threshold 4M/time 20s و rate 16M). نام‌های همان اجرا (`limit-speed-4M-8M`، `limit-speed-16M`) با بازبینی ۲۰۲۶-۱۲-۰۸ عوض شدند؛ شکل فعلی در D3 و ردیف‌های همین جدول است.

## ۷. باز

- **نمایش burst سمت مشتری.** فرم تمدید (Docs/36) محور پایه را انتخاب می‌کند و ردیف بازِ پهنای‌باند را پنهان می‌کند؛ burst همچنان در estimate و فرم نیست (D2). تستر `/plans` فقط برای ادمین است.
- قابل‌تنظیم‌کردن burst-time/threshold (D6) و پهنای باند نامتقارن rx/tx و ردیف ترکیبی traffic+speed (D4) — رد شده‌ها، نه بازها.
- بازنشستگی بلاک‌های refresh گاردشده (Docs/35 §۸ + بلاک جدید این سند) پس از یک release.
- seedهای اولیهٔ Simorgh (repo جدا `panel-data`): اجرای دو فایل روی دیتابیس محلی + تأیید تستر `/plans` روی شش پلن — هم‌پنجره با انتشار این release.
