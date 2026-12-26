# Docs/17-xui-traffic.md — مدل ترافیک و گزارش x-ui: تصمیمات جلسات ۲۰۲۶-۱۰-۱۵

> **English summary**: Decision record closing **T1 (x-ui traffic data model)** and **T2 (quota/expiry enforcement)** from Docs/16, through two owner dialogues on 2026-10-15. Decided: **D5** delta-row traffic model (per-day rows in `TrafficData`, view computes period totals); **D6 (revised)** the counter anchor lives on `Renewal` as nullable columns (`LastSeenCounter`, `LastPollTime`) — no separate table; **D7** zero rows as liveness proof; **D8** multi-day gap distribution (weights = historical daily average, else uniform; epoch during gap = no fabricated history); **D9** reuse the existing renewal transaction pattern; **D10** manual x-ui edits destroy cumulative truth — epoch alarm is the detector; **D11** period total exact, daily split approximate (amended by D14); **D12** reset-at-renewal is part of the enforcement protocol; **D13 — T2 CLOSED** enforcement is **server-side** (x-ui `total`/`expiry`/`limitIp` pushed per renewal, panel does warnings + reconciliation only, **no watchdog in the collector** — this explicitly overrides Docs/16 §3's "panel-only" default); **D14** `Renewal.TrafficUsed` (accumulating, sole-writer-disciplined) is the decision source of truth for x-ui realms, `TrafficData` stays display/audit. Implemented in the first session: schema (the four `Renewal` columns and `SessionId` widening to `VARCHAR(64)`, now folded into `Renewal.sql`/`TrafficData.sql`), `TotalPlanState` zero-row `LastConnectTime` patch, the `XuiPanel` project skeleton with central Features→key dispatch (D2), the `XuiTrafficCollector` Quartz job, and the per-dataplane `IPlanUsageReader` decision reads. In a follow-up session (2026-10-15) `XuiApiService`/`IXuiApi`/`XuiClientModel` were **rewritten against the alireza0/x-ui v1.12.0 contract as code-verified from the official source** (`xui/API/inbounds/...` paths, uuid-keyed update/del, `msg`/`obj` envelope, two-layer `settings`, explicit `WebApiConfig.InboundId`, `onlines`, 401→re-login retry); a one-time live probe (fetch `xui/API/openapi.json`, matrix below) gated activation (hostnames removed per Docs/23). **2026-10-15 (third pass) fleet update:** the original v1.12.0 host is **not operational**; the live fleet is two production hosts (names removed per Docs/23), both x-ui **v1.14.0**. The contract was re-code-verified against the v1.14.0 source: the `xui/API/inbounds` route table and inbound handlers are byte-identical to v1.12.0 (only additive, unused `server/getMinecraftProfile`), login/envelope/cookie behavior unchanged, client-model fields unchanged, and the last open probe row (restart-on-update) is now source-answered — see §4. The probe target moved to those two hosts (one-time run, 2026-10-16; repeated verification now runs on the local test VM only — Docs/23). **2026-10-18 session:** **D15** (realm user-management autonomy — exactly one centralized user-management authority per realm; mixed data-planes stay unsupported and the fail-loud credential guard remains, §5 item 4 now references it) and **D16** (stacked plan accumulation for x-ui realms: new expiry = `max(now, current expiry) + days`, the pushed `totalGB` = cumulative remaining at purchase + the new share with counter reset, both frozen once on the new `Renewal.ExpirationDate`/`Renewal.CumulativeTrafficLeft` columns whose sole writer is `PlanApplication.Renewal`; `TotalPlanState` reads the stored expiry and x-ui decision reads become `CumulativeTrafficLeft − TrafficUsed`); §5 items 1/2 accepted as operational risk, item 3 closed for x-ui. **2026-11-28 — D17** (sweep ownership = panel accounts: the hourly `DeactivateInvalidRadiusUsers` only disables usernames that have a `PlanState` row — an unknown client such as the operator's `probe` is never touched, on x-ui and User Manager alike; the adapter contract is `SweepDeactivateUsers` returning the names it disabled, logged once per server when non-empty; the targeted x-ui paths drop the 18-char name-shape filter that rejected the 19–32-char D3 VPN names).

ادامه‌ی مستقیم [Docs/16](16-multi-server-panel.md) (جلسه‌ی ۱۴۰۵/۰۷/۲۲ + مکمل ۲۰۲۶-۱۰-۱۴). این سند T1 و T2 را می‌بندد و قواعد بهره‌برداری پیرامون آن‌ها را ثبت می‌کند.

> **سیاست ۱۴۰۵/۰۸/۲۹ (Docs/23):** نام میزبان‌های زنده و ارجاع‌های ریپوی زیرساخت اجرایی از این سند حذف شد؛ probeهای آینده فقط روی VM لوکال تستی اجرا می‌شوند.

## ۱. زمینه و کدهای مرجع

- `TotalPlanState.sql` — «باندهای ترافیک» renewal با پنجره‌های جمع تجمعی؛ `LastConnectTime = MAX(StartSession)` روی همه‌ی ردیف‌های TrafficData.
- `PlanApplication.cs:291-365` — تمدید تراکنشی است: tx محلی (کیف پول + Renewal + History) دور `SyncUserAndActive`؛ در خطا rollback + جبران `DeactivateUsers`؛ تست در `RenewalRollbackTest.cs`.
- `AccountMonitoringService.cs:27-109` — غیرفعال‌سازی/حذف از `plan.LastConnectTime`؛ هشدار پایان پلن از `TrafficLeft`.
- `TrafficDataRepository` + `RealmRepository.TryLockTrafficSync` — قفل realm با `LastTrafficSync` (آستانه‌ی ۳۰۰ ثانیه‌ای `RenewalBusiness.UpdateTrafficDataTimeSecondLimit`).
- `PlanController.cs:22` — `PlanState` (شامل `TrafficUsed`) به فرانت؛ مستقل از دیتاپلین.
- probe نسخه‌ی alireza0 v1.12.0 در زمان این جلسه هنوز اجرا نشده بود (رکورد کامل در سمت زیرساخت بالادستی؛ ارجاع حذف شد — Docs/23).

## ۲. تصمیم‌های قطعی‌شده

### D5 — مدل ترافیک ردیف-دلتا ✅

کلکتور x-ui ردیف دلتای روزانه در `TrafficData` می‌نویسد؛ جمع دوره همان `PlanState.TrafficUsed` (ویو) می‌ماند. جدول `TrafficBaseline` ساخته نمی‌شود — ریاضی باندهای ویو از دل ردیف‌های دلتا سهمیه را حساب می‌کند. اینواریانت مالک دوباره بیان می‌شود: *بعد از هر poll موفق، TrafficUsed (باند فعال) == شمارنده‌ی x-ui*.
*اصلاح D14:* ویو منبع نمایش همگانی می‌ماند اما منبع تصمیم فقط برای Radius است؛ برای x-ui منبع تصمیم ستون `Renewal.TrafficUsed` است.

### D6 — لنگر شمارنده روی `Renewal` ✅ (بازنگری جلسه‌ی دوم، تأیید مالک)

ستون‌های `LastSeenCounter BIGINT NULL` و `LastPollTime DATETIME NULL` روی `Renewal` اضافه می‌شود؛ **جدول جدا ساخته نمی‌شود**. دلتا = `current − LastSeenCounter`؛ `current < LastSeenCounter` ⇒ epoch غیرمنتظره ⇒ دلتا = `current` + آلارم (تشخیص ویرایش دستی، D10)؛ renewal جدید ⇒ لنگر NULL ⇒ اولین poll: دلتا = شمارنده، بدون آلارم. چون هنوز چیزی release نشده، سناریوی مهاجرت سرور وسط renewal مطرح نیست و reset-at-renewal (D13) عمر لنگر را دقیقاً برابر عمر renewal می‌کند. لنگر فقط لوله‌کشی مکانیکی است؛ حقیقت مصرف در `TrafficData` + ویو (D5/D11) و — پس از D14 — حقیقت تصمیم در `Renewal.TrafficUsed`. قیود:

1. هر reset شمارنده‌ی آغازشده از پنل (تمدید، چرخش UUID اگر شمارنده را صفر کند، تعویض سرور realm در آینده) باید لنگر را از طریق adapter بازمتن کند.
2. اگر سرور x-ui فعال realm عوض شود، کلکتور دلتاها را از سرور غیرفعال رد می‌کند (بررسی NasId ردیف آخر) تا پاک‌سازی شود — پیاده‌سازی: `GetLastNasId`؛ در تعویض سرور دلتا صفر و لنگر re-base می‌شود + هشدار.
3. **(Docs/43 D6)** `LastPollTime` علاوه بر این، سیگنال تازگیِ همگام‌سازی لحظه‌ای است: poll جوان‌تر از `XuiTrafficOptions:RefreshMinAgeSeconds` بدون خواندن راه دور `Fresh` پاسخ می‌دهد — state جدیدی برای ضدالتماس ساخته نمی‌شود.

*گزینه‌ی ردشده:* جدول `ClientCounterState` با کلید AccountId×ServerId — مقاوم‌تر برای گذار پنجره‌ای بین سرورها، اما over-engineering برای محصولی که هنوز منتشر نشده.

> **Amended by [Docs/50](50-sequential-renewal.md) phase 6 (2026-12-24).** The rejected option was the right long-term home once server moves and the migration cohort arrived.
> The anchor (`LastSeenCounter`) and the poll time (`LastPollTime`) now live on **`DataPlaneBinding`** — one row per account (`UNIQUE(AccountId)`; a realm move re-bases the anchor through the server-change path, so no AccountId×ServerId key is needed).
> `XuiTrafficAccounting.Compute` takes the anchor and the poll time as parameters; `XuiTrafficSync` reads and writes them on the binding, in the same transaction as the traffic rows and the renewal's usage columns.
> `AccountRadiusSyncXuiService.SyncUserAndActive` re-bases the binding on a push; `PlanUsageReader` reads the binding for the "authoritative renewal columns" signal.
> The D11 anchor phase of `DataPlaneBinding.sql` copies each account's latest renewal anchor, idempotently.
> Across the deploy window of that copy `XuiTrafficAccounting.AnchorOf` rules which source governs a poll: a renewal the previous release polled after the copy is the fresher truth, and a purchase it settled after the binding's last poll voids the anchor (its push reset the counter).
> The two `Renewal` columns are one-release leftovers: read only through that rule until the copy has run on production, then dropped (root `TODO.md`).

### D7 — ردیف صفر ✅

روزی یک ردیف برای هر کلاینت فعالِ pollشده حتی وقتی شمارنده تغییر نکرده (مدرک liveness + تشخیص گپ). SessionId مصنوعی باید زیر `UK_TrafficData_NasId_SessionId` یکتا بماند، از جمله تمدید وسط روز (دو ردیف همان روز، دو باند متفاوت): `xui:{accountId}:{renewalId}:{yyyyMMdd}`. **پیامد (اجرا شد):** ستون `SessionId` از `VARCHAR(8)` به `VARCHAR(64)` widening شد (اکنون داخل `TrafficData.sql`) و `LastConnectTime` ویو فقط از ردیف‌های با ترافیک مثبت پیش می‌رود (وگرنه منطق رهاشدگی می‌شکست — پچ `TotalPlanState.sql`).

### D8 — گپ چندروزه ✅

در بازگشت poll، دلتای برگشتی *کل مصرف گپ* است: توزیع مجموع واقعی بین روزهای غایب (وزن = میانگین روزانه‌ی تاریخی کاربر اگر موجود، وگرنه یکنواخت)؛ روز آخر (امروز) باقیمانده‌ی گردکردن را می‌گیرد تا **مجموع سهم‌ها دقیقاً برابر مجموع واقعی** بماند. اگر داخل گپ epoch رخ داده باشد (مجموع نامعلوم، مثلاً restore): ردیف تاریخچه ساختگی نوشته نمی‌شود — فقط ردیف امروز با `current` + آلارم (جهت محافظه‌کارانه D10/D14).

### D9 — تراکنش تمدید ✅

الگوی موجود (`PlanApplication.cs:291-365`) بی‌تغییر برای x-ui: sync داخل tx محلی، rollback + جبران `DeactivateUsers`، job آشتی‌دهی (`DeactivateInvalidRadiusUsers`) به‌عنوان تور ایمنی — **اصلاح D17:** این تور فقط اکانت‌های دارای ردیف `PlanState` را در بر می‌گیرد؛ کلاینتِ بیرون از پنل (مثل `probe`ی اپراتور) هرگز با آن خاموش نمی‌شود. پیش‌نیاز pre-production: رفع `// TODO: check token` در `BillingApplication.PaymentCallback`.

### D10 — ویرایش دستی x-ui = مسئله‌ی باز ✅ (ثبت مقایسه)

ویرایش دستی Radius باعث *drift* می‌شود (radacct فقط-الحاقی؛ job آشتی‌دهی می‌کند)؛ ویرایش دستی x-ui می‌تواند *حقیقت تجمعی را نابود* کند (دکمه‌ی reset، ساخت مجدد، restore — تجربه‌ی ثبت‌شده‌ی زیرساخت بالادستی). **آلارم epoch** سازوکار تشخیص است (`XUI-EPOCH-ALARM` در لاگ کلکتور). ثبت شد: در rollback-restore قانون epoch بیش‌شماری می‌کند (جهت محافظه‌کارانه) — قابل قبول، ولی باید در عملیات دیده شود.

### D11 — گزارش/نمایش ✅ (اصلاح D14)

جمع دوره دقیق (`TrafficUsed`)، تفکیک روزانه برای x-ui تقریبی (توزیع گپ/سهم روزانه). متن سربرگ چارت: «تفکیک روزانه تقریبی است؛ مجموع دوره دقیق گزارش می‌شود.» کپی موازی ذخیره‌شده از جمع‌ها ممنوع بود (ریسک desync) — **D14 استثنا ثبت می‌کند**: زیر نظم sole-writer، ستون `Renewal.TrafficUsed` کپی تصمیمِ تحریم‌شده است. نوع دیتاپلین باید به فرانت برسد (تغذیه‌ی T3).

### D12 — دکمه‌ی «reset traffic» ✅

reset در تمدید = بخشی از پروتکل enforcement (D13)، نه بهداشت. وجود reset per-client، ری‌استارت Xray و… = آیتم‌های probe (§۴).

### D13 — T2 بسته شد: enforcement سمت سرور ✅ (تأیید مالک)

پنل هیچ تعهدی برای قطع کاربر در پایان پلن ندارد — این وظیفه‌ی سرور مدیریت کاربر است، دقیقاً مثل RADIUS امروز (سابقه: `UserManagerHelper.cs:12-91` پروفایل/محدودیت را از خود renewal می‌سازد). `SyncUserAndActive` = ساخت/انتساب + پوش محدودیت‌ها؛ jobهای پنل = هشدار + آشتی/پاک‌سازی غیرتمدیدی‌ها. **در کلکتور watchdog نداریم** (نقض پیش‌فرض «فقط پنل» که در Docs/16 §3 ثبت شده بود).

کدگذاری (**Encoding A، per-renewal** — آینه‌ی سابقه‌ی Mikrotik و خواسته‌ی reset-at-renewal مالک): در هر `SyncUserAndActive` → reset شمارنده‌ی کلاینت → `total = renewal.CumulativeTrafficLeft`، `expiry = renewal.ExpirationDate` (به ms) — **اصلاح D16**: سهمیه‌ی پوششده دیگر «فقط سهم جدید» نیست بلکه باقیمانده‌ی تجمعی + سهم همین renewal است؛ سطرهای پیش از D16 (ستون تجمعی NULL با TrafficLimit محدود) به خودِ `renewal.TrafficLimit` برمی‌گردند و NULL در هر محور یعنی «بدون محدودیت» (`total = 0` / `expiry = 0`). `limitIp = SimultaneousUser` دست‌نخورده. چون x-ui سهمیه را با شمارنده‌ی تجمعی کلاینت می‌سنجد (نه از زمان انتساب)، enforcement هر-renewal نیاز به همان reset دارد — و مقدار پوش آن باید تجمعی باشد وگرنه مصرفِ داخل باند جاری دوباره بخشیده می‌شود. **تکمیله‌ی Docs/43 §۱/D1**: این جفت «reset + total» یک رمزگذاری است، نه دو بخشش — `(total = R + S, used = 0)` و `(total = T + S, used = U)` سهم یکسانی می‌دهند؛ ورودیِ انباشت (`CumulativeTrafficLeft`) پیش از محاسبه با همگام‌سازی لحظه‌ای مصرف تازه می‌شود و جفت خودش دست نمی‌خورد.

**قاعده‌ی epoch (دو نگرانی جدا):**
- (الف) *بازپوش total از حقیقت پنل بعد از هر رویداد epoch*: تمدید → reset + `total = renewal.CumulativeTrafficLeft` (**اصلاح D16**: باقیمانده‌ی تجمعی + سهم جدید، نه سهمیه‌ی کامل جدید) و `expiry = renewal.ExpirationDate`؛ مهاجرت → بازتنظیم لنگر + `total = TrafficLeft`؛ epoch غیرمنتظره → `total = TrafficLeft`. بدون بازپوش، هر reset بی‌total سهمیه‌ی مصرف‌شده را دوباره می‌بخشد — همان چیزی که مالک ممنوع کرد. ⚠️ هشدار پیاده‌سازی: `SyncUserAndActive` فقط در تمدیدِ جدید (PlanApplication) صدا می‌شود؛ اگر روزی مسیر re-sync میانه‌ی renewal (مثلاً آشتی‌دهی) اضافه شود باید از شاخه‌ی `total = TrafficLeft` استفاده کند وگرنه بی‌سروصدا سهمیه را دوباره می‌بخشد.
- (ب) *آلارم فقط برای epoch غیرمنتظره* (reset/restore دستی) برای توجه عملیات.

شاخه‌ی چرخش UUID (منوط به probe): اگر `updateClient` شمارنده‌های per-client را نگه دارد (محتمل — آمار با email کلاینت کلید می‌خورد)، چرخش یک رویداد غیرترافیکی است (نه reset، نه بازپوش)؛ اگر صفر کند، خودِ فلوِ چرخش (سمت adapter، نه کلکتور) باید `total = TrafficLeft` را در لحظه‌ی چرخش بازپوش کند.

### D14 — `Renewal.TrafficUsed` = حقیقت تصمیم برای x-ui ✅ (تأیید مالک، جلسه‌ی دوم)

چهار ستون روی `Renewal`:

| ستون | نقش |
| --- | --- |
| `LastSeenCounter BIGINT NULL` | لنگر مکانیکی — مبنای دلتا، تشخیص epoch (D6) |
| `LastPollTime DATETIME NULL` | تشخیص گپ/liveness (D8) |
| `TrafficUsed BIGINT NOT NULL DEFAULT 0` | حقیقت تصمیم؛ هر poll `+= delta`؛ در epoch غیرمنتظره `current` را می‌شمارد (محافظه‌کاری D10)؛ با renewal جدید implicitly صفر می‌شود |
| `LastActiveTime DATETIME NULL` | سیگنال رهاشدگی؛ فقط وقتی `delta > 0` به‌روز می‌شود |

خوانش‌های تصمیم **per-dataplane** می‌شوند: realmهای x-ui → ستون‌های Renewal (**اصلاح D16**: `TrafficLeft = CumulativeTrafficLeft − TrafficUsed` در renewal فعال، انقضا از `Renewal.ExpirationDate`؛ سطرهای پیش از D16 — ستون تجمعی NULL با TrafficLimit محدود — همچنان از ویو می‌خوانند)؛ realmهای Radius → ویو، بی‌تغییر. مصرف‌کنندگان: `VpnApplication` (گارد `TrafficLeft < 1`)، `AccountMonitoringService` (هشدار پایان + رهاشدگی) و `PlanApplication` (شرط realm-فاصله‌دار تمدید) — همه از `IPlanUsageReader` می‌خوانند. **اصلاح D11:** کلکتور هم‌زمان در یک تراکنش ردیف‌های `TrafficData` و ستون‌های مصرف Renewal را می‌نویسد؛ اما برابری جمع view و ستون Renewal فقط وقتی برقرار است که baseline لازم در `TrafficData` وجود داشته باشد. **اصلاح D5:** نمایش جاری مصرف x-ui از snapshot تصمیم می‌خواند؛ view همچنان منبع تاریخچه‌ی نمودار و خوانش Radius است. **اصلاح Docs/43 D7:** هسته‌ی `XuiTrafficSync` با دو فراخوان `Run` و `RefreshAccount` پشت توکن پروسسی per-realm مشترک از یک `Collect` می‌گذرند. مسیر تصمیم x-ui از Renewal خوانده می‌شود؛ تاریخچه‌ی روزانه‌ی گپ همچنان تقریبی است. **(۲۰۲۶-۱۲-۱۳، Docs/46 D4):** pass کامل پس از commit جمع همه‌ی ردیف‌های `TrafficData` را با `TrafficUsed` مقایسه و فقط اضافه‌شماری (`TrafficData > TrafficUsed`) را با `XUI-TRAFFIC-DIVERGENCE` ثبت می‌کند. کم‌شماری ممکن است ناشی از baseline حذف‌شده باشد و این آلارم آن را تشخیص نمی‌دهد.

**چرا ستون انباشته جایگزین لنگر نمی‌شود؟** بعد از epoch غیرمنتظره لنگر به `current` re-base می‌شود ولی `TrafficUsed` همان `current` را روی تاریخچه سوار می‌کند — این دو به‌طور مشروع واگرا می‌شوند؛ ادغامشان سهمیه را بعد از reset دستی دوباره می‌بخشد. هر چهار ستون کار مجزا دارند؛ «ساده‌سازی» به کمتر ممنوع.

### D15 — خودمختاری مدیریت کاربر realm ✅ (جلسه‌ی ۲۰۲۶-۱۰-۱۸)

هر realm دقیقاً **یک مرجع متمرکز مدیریت کاربر** دارد؛ دیتاپلین‌های اضافی فقط در صورتی مجازند که از همان مرجع تغذیه شوند (نمونه‌ی مجاز آینده: v2ray از RADIUS همان realm). تا آن زمان **realm مخلوط پشتیبانی نمی‌شود** و گارد fail-loud چرخش credential (2026-10-16، §3) سر جایش می‌ماند؛ بند ۴ §۵ به همین تصمیم ارجاع دارد. پیاده‌سازی تغذیه‌ی v2ray از RADIUS خارج از دامنه‌ی این سند است.

### D16 — انباشته واقعی پلن‌ها در x-ui ✅ (تأیید مالک 2026-10-۱۸؛ اصلاح D13/D14)

> **Amended by [Docs/50](50-sequential-renewal.md) D1/D2/D7/D10 (implemented through 2026-12-26):** the merged stacking is replaced by sequential grants (a grant ends on its first exhausted axis, the other axis is forfeited). Since the 2026-12-26 amendment of D7, x-ui receives the **current grant only** and the client counter is **never reset**: the push sets `total = live counter + the grant's remaining traffic`, overrides `expiryTime` with the grant's own end and sets `limitIp` from the grant; the transition runs in the 300-second collector. The reset-at-renewal protocol of D12/D13 and the stacked `CumulativeTrafficLeft` push of D16 are retired. Item 3 (moving the remainder on a realm switch) is obsolete because the re-pick happens only when nothing is left.

مشکل بند ۳ §۵ (stack شدن renewalها در برابر reset هر بار — سهمیه‌ی مصرف‌شده با هر تمدید دوباره بخشیده می‌شد) برای x-ui بسته شد:

1. **زمان انباشته:** انقضای جدید = `max(الان، انقضای فعلی) + روزهای جدید`؛ تمدید بعد از انقضا → `الان + روزها`. ویو همین معنا را نمایش می‌دهد.
2. **ترافیک انباشته:** در هر تمدید، ریست شمارنده‌ی کلاینت + پوش `totalGB = باقیمانده‌ی تجمعی لحظه‌ی خرید + سهم renewal جدید` (منفی کلمپ صفر) — رشته‌ی `reset + total = renewal.TrafficLimit` در D13/Encoding A را اصلاح می‌کند. **(۲۰۲۶-۱۲-۱۳، Docs/46 D1):** ورودیِ «باقیمانده‌ی تجمعی» از `IPlanUsageReader` خوانده می‌شود (ستونهای Renewal برای x-ui — همان منبع تصمیم D14؛ ویو فقط برای بقیه‌ی دیتاپلینها)؛ خواندن مستقیم از ویو، مصرفِ seed-شده‌ی کوهورت مهاجرت را نامرئی و هر تمدیدش را بیش‌اعطا می‌کرد.
3. **تعویض realm:** باقیمانده (ترافیک و زمان) منتقل می‌شود؛ روی سرور جدید همان فرمول پوش می‌شود و کلاینت realm قدیمی با جریان موجود (`DeactivateUsers` جز realm جدید) غیرفعال/حذف می‌شود.
4. **قاعده‌ی NULL (نامحدود):** باقیمانده‌ی قبلی یا سهم جدید نامحدود → نتیجه نامحدود (`totalGB = 0`).
5. **دامنه:** فقط realmهای x-ui؛ معنای enforcement در Radius/UserManager دست نمی‌خورد و ناسازگاری pre-existing آن‌ها در بند ۳ §۵ باز می‌ماند. خوانش تصمیم برای x-ui تجمعی می‌شود (اصلاح D14) وگرنه پایش (`AccountMonitoringService`، گارد `VpnApplication`) زودتر از سرور قطع می‌کرد.

**داده و محاسبه:** دو ستون جدید روی `Renewal` (داخل CREATE TABLE در `Renewal.sql` — مجموعه‌ی fresh-install): `ExpirationDate DATETIME NULL` (یک‌بار در خرید محاسبه و ذخیره — از SQL بازگشتی در ویو پرهیز شد) و `CumulativeTrafficLeft BIGINT NULL` («باقیمانده‌ی تجمعی + سهم همین renewal» در لحظه‌ی خرید؛ NULL = نامحدود). **تنها نویسنده‌ی هر دو `PlanApplication.Renewal` است** — کلکتور آن‌ها را نمی‌نویسد (نویسندگی ستون‌های D14 همچنان کلکتور است؛ این دو ستون از آن نظم جدا هستند). `TotalPlanState` انقضای باند TopTrafficData را به‌جای `DATEADD(DAY, Created)` از ستون ذخیره‌شده می‌خواند؛ باندهای تجمعی ترافیک ویو بدون تغییرند (از قبل معنای انباشته دارند). پوش: `XuiEncoding.BuildClient` از `CumulativeTrafficLeft ?? TrafficLimit ?? 0` و `ExpirationDate` (به ms) استفاده می‌کند (fallback فقط برای سطرهای پیش از D16)؛ ریست و صفرکردن `LastSeenCounter/LastPollTime` دست‌نخورده. اینواریانت D5 درون‌باند دست‌نخورده: بعد از poll موفق، شمارنده‌ی x-ui == `TrafficUsed` renewal فعال.

### D17 — مالکیت sweep = اکانت‌های پنل ✅ (تصمیم ۲۰۲۶-۱۱-۲۸؛ اجرا شد همان روز)

**مسئله.** جاب ساعتی `JobInterval` ← `AccountRadiusSyncService.DeactivateInvalidRadiusUsers` برای هر سرور فعال یک مجموعه‌ی «معتبر» می‌ساخت و از adapter می‌خواست **هر چیزِ فعالِ دیگر** را خاموش کند (`DeactivateUserExcept`). در x-ui «هر چیز دیگر» را با فیلتر شکلِ نام محدود می‌کرد (`AccountBusiness.UsernamePattern()` — ۵ تا ۱۸ کاراکتر، فقط حروف/رقم/`_`/`-`) تا کلاینت‌های دستیِ دیگران دست نخورند؛ نتیجه وارونه شد: کلاینتِ خودِ اپراتور (مثل `probe`) که در پنل ثبت نیست، به‌محض وجود اولین ردیف پلن خاموش می‌شد و هیچ لاگی نوشته نمی‌شد. باگ هم‌ریشه: همان فیلتر شکل در مسیرهای هدفمند x-ui (`RemoveUsers`/`DeactivateUser`/`ActivateUser`) نام‌های VPN بین ۱۹ تا ۳۲ کاراکتر را می‌انداخت — نام‌هایی که طبق D3 در [Docs/22](22-panel-user-vpn-split.md) مجازند (`VpnUsernameMaxLength = 32`) ولی با الگوی ۱۸کاراکتری نمی‌خوانند؛ چنین اکانتی با تعلیق مدیریتی خاموش و با فعال‌سازی دوباره روشن نمی‌شد.

**تصمیم‌ها:**

1. **مالکیت = وجود در `PlanState`.** جاب ساعتی فقط نام‌هایی را خاموش می‌کند که ردیفِ `PlanState` دارند. چیزی که در `PlanState` نیست هرگز لمس نمی‌شود.
2. لیست «باید خاموش باشد» روی هر سرور = `همه‌ی نام‌های PlanState − (Active و هم‌realm با سرور)`. سه دسته را می‌گیرد: `Suspended`، `Deactivated`، و `Active` متعلق به realm دیگر (کپی قدیمی).
3. فیلتر شکل اسم از مسیرهای هدفمند x-ui حذف و با «نام خالی نباشد» جایگزین شد.
4. قانون مالکیت روی Mikrotik User Manager هم اعمال می‌شود (کاربر ناشناس روتر دیگر غیرفعال نمی‌شود).
5. متد انبوه `DeactivateUserExcept` حذف و `SweepDeactivateUsers(radius, usernames)` جایش آمد؛ ورودی فقط از DB پنل می‌آید و خروجی = نام‌هایی که در همین فراخوانی خاموش شدند، تا دیسپچر فقط وقتی چیزی عوض شده یک خط لاگ بنویسد.
6. **قرارداد عملیاتی:** کلاینت‌های خودِ اپراتور روی inbound مدیریت‌شده باید یک نقطه در ایمیل داشته باشند (مثل `ops.probe`). نقطه در نام‌کاربری پنل غیرممکن است (D3 در Docs/22) پس با نام هیچ مشتری‌ای تداخل ندارد. جایگزین ساختاری: inbound جدا از `WebApiConfig.InboundId` (Photon آن را نمی‌بیند).

**قبل — قرارداد «همه‌چیز جز»:**

```csharp
// dispatcher، به‌ازای هر realm
valid = نام‌های ردیف‌های Active همان realm

// adapter x-ui
foreach (var client in ListClients(radius))
    if (شکلِ نام = الگوی ۱۸کاراکتری پنل && !valid.Contains(client.Email) && client.Enable)
        disable(client);        // `probe` شکل نام را دارد ← خاموش، بدون لاگ
```

**بعد — قرارداد «فقط لیست‌شده»:**

```csharp
// dispatcher، یک مجموعه‌ی stale به‌ازای هر realm، فقط از DB پنل
managed = همه‌ی نام‌های PlanState
stale   = managed − نام‌های ردیف‌های Active همان realm

// adapter (x-ui و User Manager یکسان)
foreach (var client در کلاینت‌های فعالِ فهرست‌شده که نامشان در stale است)
    disable(client);            // نام‌های خاموش‌شده به دیسپچر برمی‌گردند
// `probe` ردیف PlanState ندارد ← در stale نیست ← هرگز لمس نمی‌شود
```

**مثال (`probe`).** سرور x-ui با `RealmId = 1`؛ `PlanState`: `User99` (Active، realm 1) و `User3` (Active، realm 3)؛ کلاینت‌های روی inbound: `User99`، `User3`، `probe`، `ops.probe`.

| کلاینت | در `PlanState`؟ | در stale realm 1؟ | نتیجه‌ی sweep |
|---|---|---|---|
| `User99` | بله — Active، realm 1 | خیر | دست‌نخورده |
| `User3` | بله — Active، realm 3 (کپی قدیمی روی realm 1) | بله | خاموش |
| `probe` | خیر | خیر | دست‌نخورده (قبلاً: خاموش، بدون لاگ) |
| `ops.probe` | خیر | خیر | دست‌نخورده |

لاگ — فقط چون چیزی واقعاً خاموش شده: `Radius reconciliation disabled accounts: (server-id=…, server=…, realm-id=1, users=[User3])`.

**اجرا شد (۲۰۲۶-۱۱-۲۸).** قرارداد: `IInfraAccountRadiusSyncService.SweepDeactivateUsers` (جای `DeactivateUserExcept`؛ stub ‌RadiusDesk فقط امضا عوض کرد). دیسپچر: `AccountRadiusSyncService.DeactivateInvalidRadiusUsers` + `DisableStaleAccounts` (مجموعه‌ی stale به‌ازای هر realm با `ILookup` — realm بدون ردیف پلن مجموعه‌ی خالی می‌گیرد، نه استثنا). x-ui: `AccountRadiusSyncXuiService` — `DeactivateUser` و `SweepDeactivateUsers` هر دو به هلپر مشترک `DisableClients` می‌روند (یک `ListClients`، فقط کلاینت‌های در مجموعه و فعال)، `IsManagedClient` حذف شد. User Manager: `SweepDeactivateUsers` یک `LoadAll` زیر token قفل per-server (اصلاح H16 حفظ شد)، عضویت دقیق بدون regex. تست‌ها: `XuiAccountSyncTest.{SweepDeactivateUsers_DisablesOnlyListedEnabledClients_AndReturnsThem, SweepDeactivateUsers_EmptyList_DoesNotTouchTheServer, RemoveUsers_RemovesOnlyRequestedClients, TargetedPaths_DoNotDropVpnUsernamesLongerThanThePanelPattern}`، `AccountRadiusTest.DeactivateInvalidRadiusUsers_XuiRealm_ForeignClientIsNeverTouched`، `SyncUserActiveInactiveRemoveTest` (VM لوکال).

**پیامدهای بهره‌برداری:**

- **Rollout بدون مهاجرت.** اکانت‌هایی که تا حالا با sweep قدیم خاموش شده‌اند را Photon روشن نمی‌کند (نامشان برایش ناشناخته است) — یک‌بار دستی در x-ui فعال شوند؛ اگر زودتر از deploy لازم باشند فعلاً rename (بند ۶).
- **اولین اجرا بعد از deploy:** اکانت‌های تعلیق‌شده‌ی دارای نام ۱۹–۳۲ کاراکتی که قبلاً رد می‌شدند خاموش می‌شوند (رفتار درست).
- **یتیم‌ها:** کلاینتی که Photon ساخته ولی ردیف DBاش گم شده (فقط با restore دیتابیس؛ مسیر hard-delete اکانت وجود ندارد) دیگر با جاب ساعتی خاموش نمی‌شود؛ انقضا/سهمیه‌ی خودِ x-ui برقرار می‌ماند و کلکتور همان هشدار `unknown x-ui client skipped` را می‌دهد.
- **تداخل نام:** اگر مشهری هم‌نام یک کلاینت خارجی ثبت شود، `SyncUserAndActive` آن کلاینت را takeover می‌کند (رفتار موجود)؛ فقط قرارداد بند ۶ جلویش را می‌گیرد — گارد کد اضافه نمی‌شود. import/adopt کلاینت‌های خارجی به‌عنوان اکانت پنل خارج از دامنه است.

## ۳. قواعد بهره‌برداری

- **Sole-writer**: کلکتور ردیف‌های TrafficData و ستون‌های Renewal را در یک tx محلی می‌نویسد؛ rollback هر دو را دست‌نخورده می‌گذارد (تست شده).
- **قفل realm**: `TryLockTrafficSync` با آستانه‌ی اختصاصی زیر کرانس (`XuiTrafficOptions.LockThresholdSeconds = 240` < `IntervalSeconds = 300`) — آستانه‌ی ۳۰۰ثانیه‌ای Radius دقیقاً برابر کرانس ۵دقیقه‌ای است و روی مرز مسابقه می‌کند. قفل مشترک با `UpdateTrafficData` روی `LastTrafficSync` است؛ گرفتن متناوبش بی‌خطر است (برای realmهای x-ui کار خاصی برای sync ساعتی نیست).
- **یک سرور x-ui در هر realm**: `LoadAllActiveRadius` دداپ per-realm ندارد؛ کلکتور خودش GroupBy/First می‌کند. realm مخلوط x-ui+Radius به‌عنوان دیتاپلین تصمیم پشتیبانی نمی‌شود (بند بازها).
- **کلاینت ناشناس** در پنل x-ui → کلکتور skip + لاگ می‌کند (سیگنال آشتی‌دهی) و sweep ساعتی هرگز به آن دست نمی‌زند؛ حذف/غیرفعال‌سازی/فعال‌سازی فقط کلاینت‌هایی را لمس می‌کند که **نامشان در `PlanState` است** (D17) — نه با فیلتر شکلِ نام (`AccountBusiness.UsernamePattern` که نام‌های ۱۹–۳۲ کاراکتری D3 را می‌انداخت). کلاینتِ خودِ اپراتور (مثل `probe`) همین‌طور مصون می‌ماند؛ برای مصونیت از تداخل نام: ایمیل نقطه‌دار (مثل `ops.probe`) یا inbound جدا (D17 بند ۶).
- **`ChangeVpnPassword` برای x-ui چرخش UUID است** (D4 اجرا شد، ۲۰۲۶-۱۰-۱۶): دیسپچر یک UUID per-request می‌سازد و به همه‌ی سرورهای x-ui پاس می‌دهد؛ adapter پچ-only آپدیت را با کلید UUID زنده‌ی پنل اعمال می‌کند (بدون `ResetClientTraffic`، بدون بازنویسی لنگرهای renewal) و همان UUID را برمی‌گرداند؛ `VpnApplication` مقدار بازگشتی را در `VpnPassword` ذخیره می‌کند و `LastCredentialRotateTime` را stamp می‌کند (throttle پیش‌فرض ۶۰ دقیقه). نبودن کلاینت روی پنل → `UserException`.

## ۴. ماتریس probe قرارداد (تأیید نهایی پیش از ثبت سرور)

قرارداد از سورس رسمی `alireza0/x-ui` کد-تأیید شده و در `XuiApiService` پیاده است. **به‌روزرسانی ناوگان ۱۴۰۵/۰۷/۲۴**: میزبان v1.12.0 اجرایی نیست؛ هدفِ ثبت و probe هر دو سرور زیرساخت با **v1.14.0** بودند (نام‌ها حذف شد — Docs/23). مقایسه‌ی سطر-به-سطر سورس v1.12.0 و v1.14.0 (جلسه‌ی سوم ۲۰۲۶-۱۰-۱۵): جدول مسیرهای `xui/API/inbounds` در `web/controller/api.go` و بدنه‌ی هندلرها در `web/controller/inbound.go` **بایت‌به‌بایت یکسان**؛ تنها تغییر additive و بی‌ارتباط `server/getMinecraftProfile` است. login (`index.go`)، پاکت `{success,msg,obj}`، کوکی `x-ui` با `Path=basePath`، و فیلدهای مدل کلاینت (`id/email/totalGB/expiryTime/limitIp/enable`) نیز در v1.14.0 بدون تغییرند. **✅ اجرا شد (۱۴۰۵/۰۷/۲۴ = ۲۰۲۶-۱۰-۱۶)**: هر دو سرور **۱۴/۱۴ PASS** — تفکیک 307/401 با هدر `X-Requested-With`، login JSON + کوکی `x-ui` با `Path`، openapi 3.0.3 با همه‌ی مسیرهای مصرفی، `settings` دولایه، ردیف stats با تولد enable=true، **بقای ردیف email-keyed زیر چرخش UUID** (up/down/total/expiry بدون تغییر)، reset کلیدخورده با email، onlines با lastSeen برحسب **ثانیه**، حذف کلاینت + ردیف stats؛ هر دو اجرا **بدون ری‌استارت Xray** (pid/lstart یکسان، journal پاک، سشن‌های برقرار دست‌نخورده) و فقط با کلاینت تستی `kiloprobe`. رکورد کامل + اسکریپت در ریپوی زیرساخت بالادستی نگه داشته می‌شود (ارجاع حذف شد — Docs/23). این اجرا **یک‌باره** بود؛ از Docs/23 تأیید تکرارشونده‌ی قرارداد فقط روی VM لوکال تستی اجرا می‌شود.

> **نکته‌ی سرور دوم زیرساخت** (پنل restore-شده): شمارنده‌های احتمالاً بازتنظیم‌شده — طبق D6/D10 اولین poll بعدی برای کلاینت‌های موجود باید epoch-alarm و re-base لنگر را انتظار داشته باشد؛ در سناریوی تست، لنگر اولین poll خودش NULL است و دلتا = شمارنده‌ی جاری بدون آلارم.

| عملیات | سؤال دقیق | پاسخ کد-تأییدشده از سورس v1.12.0 |
| --- | --- | --- |
| login/session | endpoint، کوکی نشست، TTL، 401 | `POST {webBasePath}login` با JSON `{username,password}`؛ پاسخ **همیشه HTTP 200** با `{success,msg,obj}` — موفقیت فقط از `success`؛ کوکی نشست نام `x-ui` با `Path=basePath`؛ انقضای سشن فقط با هدر `X-Requested-With: XMLHttpRequest` → **401 JSON**، وگرنه 307 redirect به HTML لاگین؛ کلاینت: 401 → پاک‌کردن کوکی → یک re-login + retry |
| listInbounds + آمار | فیلدهای per-client up/down/total؛ ساختار settings/clientStats | **`GET xui/API/inbounds/`** (نه POST list)؛ `id` عددی int؛ کلاینت‌ها داخل فیلد `settings` که خودش **JSON string** است (parse دوطبقه: `settings→clients[]`)؛ آمار در `clientStats[]` با `email, up, down, total, expiryTime, enable, reset, inboundId` |
| addClient | بدنه، inbound مقصد | `POST xui/API/inbounds/addClient` بدنه `{id, settings}`؛ `id` **فقط صریح از کانفیگ** (`WebApiConfig.InboundId`) — «اولین inbound» روی سرور چند-inbound (کاربران 443 + carrier 8443) اشتباه است |
| updateClient + **رفتار شمارنده هنگام تغییر UUID** | آیا `updateClient` شمارنده‌ها را نگه می‌دارد؟ | `POST xui/API/inbounds/updateClient/{uuid-فعلی}`؛ شمارنده‌ها **keyed-by-email** هستند ⇒ تغییر UUID شمارنده‌ها را حفظ می‌کند — پایه‌ی drift-safe بودن کلید UUID و شاخه‌ی چرخش D13 (رویداد غیرترافیکی) |
| delClient | مسیر، رفتار آمار | `POST xui/API/inbounds/{id}/delClient/{uuid}` — کلید **UUID** است |
| resetClientTraffic per-client | همان دکمه‌ی reset؟ | `POST xui/API/inbounds/{id}/resetClientTraffic/{email}` — تنها عملیات کلیدخورده با **email** |
| counter-SET | آیا API برای *ستکردن* شمارنده هست؟ | نیست — reset-at-renewal (D12/D13) همان reset per-client است |
| وضعیت آنلاین | قابل دریافت است؟ | بله: `POST xui/API/inbounds/onlines` → `obj: [{email, ips: {ip: lastSeen}}]`؛ طبق OpenAPI نسخه‌ی v1.14.0 مقدار lastSeen **unix-seconds** است (نه ms) — پنل ما مقدار را تفسیر نمی‌کند و فقط کلیدهای IP را مصرف می‌کند (`GetActiveConnections`)، پس بی‌اثر؛ متصل شد به `GetActiveConnections` (نگاشت IP→`UserConnectionBinding`) |
| `total` | بایت؟ 0=نامحدود؟ | فیلد `totalGB` = **بایت** (با وجود نام)؛ **0 = نامحدود**؛ «نامحدود» باید صریح 0 سریالایز شود |
| `expiry` | timestamp یا روز؟ 0=هرگز؟ | فیلد `expiryTime` = **ms-epoch**؛ **0 = هرگز**؛ **منفی = فعال‌شدن از اولین مصرف** |
| `limitIp` | نگاشت `SimultaneousUser` | مستقیم |
| rate-limit | وجود دارد؟ | **نه** (شکاف قابلیت نسبت به Radius) |
| flush آمار | فاصله‌ی flush شمارنده‌ها | شمارنده‌های panel DB هر ~۱۰s flush می‌شوند؛ کرانس ۵دقیقه‌ای کلکتور امن است (بدون تغییر) |
| restart-on-update | آیا add/update کلاینت Xray را ری‌استارت می‌کند؟ | **پاسخ از سورس v1.14.0** (`web/service/inbound.go`): در مسیر عادی **خیر** — تغییرات کلاینت با gRPC زنده‌ی Xray اعمال می‌شوند (`AddUser`/`RemoveUser` با کلید email)؛ `needRestart=true` فقط fallback در شکست gRPC است و توسط cron ده‌ثانیه‌ای `IsNeedRestartAndSetFalse→RestartXray` اجرا می‌شود. پس چرخش UUID (D4) در مسیر عادی بدون قطعی inbound است؛ throttle همچنان توصیه‌شده باقی می‌ماند چون مسیر fallback ری‌استارت کل Xray را قطع می‌کند. تأیید زنده‌ی این رفتار در probe یک‌باره‌ی ۱۴۰۵/۰۷/۲۴ (Docs/23). |

نتایج probe زنده → ✅ در رکورد probe سمت زیرساخت بالادستی ثبت شد (اجرای ۲۰۲۶-۱۰-۱۶، هر دو سرور ۱۴/۱۴؛ ارجاع حذف شد — Docs/23).

## ۵. ثبت مسائل باز

1. **ویرایش دستی** (D10): آلارم epoch مسیر تشخیص است؛ مسیر درمان خودکار تعریف نشده. **پذیرفته شد (۲۰۲۶-۱۰-۱۸)** به‌عنوان ریسک عملیاتی — درمان بر عهده‌ی اوپراتور سرورهاست، `XUI-EPOCH-ALARM` ابزار اوست.
2. **بیش‌شماری restore**: قانون epoch روی rollback-restore بیش‌می‌شمارد + اگر enforcement به شمارنده‌ی برگشته نگاه کند ریسک **قطع زودهنگام**. **پذیرفته شد (۲۰۲۶-۱۰-۱۸)** به‌عنوان ریسک عملیاتی — همانند بند ۱، تشخیص با آلارم و درمان دستی اوپراتور؛ مسیر درمان خودکار ساخته نمی‌شود.
3. ~~**ناسازگاری enforcement انباشته/per-renewal**~~ — **برای x-ui بسته شد (D16، ۲۰۲۶-۱۰-۱۸)**: انباشت واقعی پلن‌ها با ستون‌های `ExpirationDate`/`CumulativeTrafficLeft` و پوش تجمعی پیاده شد. ناسازگاری pre-existing در Radius/UserManager (stack شدن renewalها در برابر reset هر بار) **باز می‌ماند** — خارج از دامنه‌ی D16. **(۲۰۲۶-۱۲-۰۸، Docs/43 D3):** همگام‌سازی لحظه‌ای مصرف فقط برای x-ui پیاده شد؛ به‌روزرسانی تک‌اکانتی User Manager (خواندن session های یک نام‌کاربری از watermark، با تأیید روی VM به‌خاطر F5) نیز باز است — Docs/43 §۷.
4. **realmهای mixed-datum** پشتیبانی نمی‌شوند: ردیف سرور x-ui = `Xui|V2ray` در features؛ realm با دو دیتاپلین تصمیم روشنی ندارد. در مسیر تغییر credential دیسپچر از ۲۰۲۶-۱۰-۱۶ به‌صورت defensive با `UserException` fail-loud می‌شود (قبل از fan-out)؛ بقیه‌ی مسیرها همچنان تصمیم‌ندارند. **ارجاع به D15**: تا تغذیه‌ی دیتاپلین اضافی از مرجع واحد realm پیاده نشود، این گارد سر جایش می‌ماند.
5. **T3** (پیشنهاد باقی‌مانده): kind در payload های plan-info + گارد `UserException` در adapterها؛ `SendCertEmail` باید در `VpnApplication` *قبل از* `GetDefaultCertificate` گیت شود.
6. ~~**T4** (پیشنهاد باقی‌مانده): فرمول پهنای‌باند اگر `BandWidth` روی ردیف سرور x-ui ست شود کار می‌کند؛ `MaxClients` به‌عنوان گیت دوم در `GetAvailableRealm`.~~ — **بسته شد (۲۰۲۶-۱۰-۱۹، T4-A..T4-E در Docs/16 §3)**: فرمول باند همان‌طور نرم ماند؛ گیت دوم تعداد اجرا شد — ستون `Server.MaxClients INT NULL` (خالی/صفر = خاموش)، سقف مؤثر = min سقف‌های مثبتِ سرورهای x-ui فعال realm (هر اکانت روی همه‌ی آن‌ها ساخته می‌شود)، شمارش = اکانت متمایز با بالاترین `RowNumber` گذرنده (پلن بدون realm در همه‌جا)، انتخابپذیری = باند > 0 **و** شمارش < سقف، آلارم `Low Capacity (clients)` در ≥۹۰٪ تعداد. **تصحیح ۱۴۰۵/۰۹/۰۶**: پیش‌فرض «ردیف با بالاترین `RowNumber` گذرنده» نادرست بود — `PlanState` یک‌ردیفی است و realm به اکانت تعلق دارد؛ شمارش = تعداد ردیف‌های فعال هر realm (Docs/14 M52).

## ۶. چه چیزی این جلسه پیاده شد

| قطعه | فایل(ها) |
| --- | --- |
| اسکیما: ۴ ستون Renewal + widening `SessionId` به `VARCHAR(64)` | `Database/LocalDatabase/Renewal.sql` + `TrafficData.sql` (داخل مجموعه‌ی fresh-install؛ initializer تست خودکار اجرا می‌کند) |
| پچ ویو: `LastConnectTime` فقط از ردیف‌های ناصفر | `Database/LocalDatabase/TotalPlanState.sql:77` (تغییر معنایی Radius: سشن باز بی‌بایت دیگر last-connect را جلو نمی‌برد) |
| بیت `ServerFeature.Xui = 0x4`، کلید `RadiusType.Xui` | `ServerFeature.cs`، `RadiusType.cs` |
| نگاشت مرکزی Features→کلید (D2، جایگزین ~۹ switch) | `Infrastructure/Radius/ServerFeatureExtensions.cs`؛ بازنویسی `AccountRadiusSyncService`/`SessionRadiusSyncService` با `GetRequiredKeyedService` |
| پروژه‌ی `XuiPanel` (T5) | `WebService/{IXuiApi, XuiApiService, XuiClientModel}` (قرارداد mock)، `Application/{AccountRadiusSyncXuiService, SessionRadiusSyncXuiService, XuiEncoding}`، `ServiceFactory.AddXuiPanelServices` |
| SyncUserAndActive طبق D13 + بازمتن کردن لنگر | `AccountRadiusSyncXuiService.SyncUserAndActive` (reset → total/expiry/limitIp → `LastSeenCounter/LastPollTime = NULL` داخل همان tx تمدید) |
| کلکتور (فقط گزارش/حسابداری — بدون watchdog) | `XuiTrafficCollector` (Quartz، `[DisallowConcurrentExecution]`، کرانس قابل‌تنظیم `XuiTrafficOptions`، پیش‌فرض ۵ دقیقه)، `XuiTrafficSync`، `XuiTrafficAccounting` (D6/D7/D8/D14 خالص و تست‌پذیر)، `XuiTrafficRow` |
| batch repoها | `IRenewalRepository.GetLatestByAccountIds`، `ITrafficDataRepository.{Fetch(nas,sessionIds), GetLastNasId}`، `IRealmRepository.TryLockTrafficSync(ids, threshold)` |
| خوانش تصمیم per-dataplane (D14) | `IPlanUsageReader`/`PlanUsageReader` + بازسیم‌کشی `VpnApplication.SendCertEmail`، `AccountMonitoringService.InactiveAbandonedUsers`، `PlanApplication.Renewal` |
| تست‌ها | `Tests/Facts/Xui/{XuiTrafficAccountingTest, XuiAccountSyncTest, XuiTrafficSyncTest, PlanUsageReaderTest}` + mockهای `XuiApiMoq`، `RenewalRepositoryMoq.GetLatestByAccountIds`، `TrafficDataRepositoryMoq` (با undo تراکنشی)، `RealmRepositoryMoq` |
| **جلسه‌ی دوم ۲۰۲۶-۱۰-۱۵: بازنویسی قرارداد API طبق سورس v1.12.0** | `WebApiConfig.{BasePath,InboundId}`؛ `XuiClientModel` (کدگذاری `totalGB`/`expiryTime` با 0)، `XuiOnlineClientModel`؛ `IXuiApi` (update/del با UUID فعلی، `ListOnlineClients`)؛ `XuiApiService` (مسیرهای `xui/API/...`، پاکت `msg/obj`، parse دوطبقه، هدر AJAX، 401→re-login یک‌باره)؛ syncها uuid-keyed + `GetActiveConnections` از onlines؛ `XuiEncoding.ToExpiryTime→long`؛ تست‌های `XuiApiTransportTest` + `XuiSessionSyncTest` |
| **جلسه‌ی ۲۰۲۶-۱۰-۱۸ (D16 — انباشته واقعی پلن‌ها + اصلاح D13/D14 + D15)** | اسکیما: `Renewal.{ExpirationDate, CumulativeTrafficLeft}` داخل `Renewal.sql`؛ `TotalPlanState.sql` انقضا از ستون ذخیره‌شده؛ `RenewalEntity` + محاسبه/ذخیره در `PlanApplication.Renewal` (`LaterOf` + `StackRemainingTraffic`، تنها نویسنده)؛ پوش تجمعی در `XuiEncoding.BuildClient`/`ToExpiryTime` (fallback سطرهای پیش از D16)؛ `PlanUsageReader.BuildSnapshot` (`CumulativeTrafficLeft − TrafficUsed` + fallback ویو)؛ تست‌ها: `RenewalStackingTest` (سناریوهای ۱–۶)، `XuiAccountSyncTest.SyncUserAndActive_{StackedRenewal,UnlimitedStack}`، `PlanUsageReaderTest.{XuiRealmWithStackedRenewal_ReadsCumulativeColumns, XuiRealmWithPreD16Renewal_FallsBackToTheView}` |
| **جلسه‌ی سوم ۲۰۲۶-۱۰-۱۹ (T4 — گیت ظرفیت تعداد realmهای x-ui)** | اسکیما: `Server.MaxClients INT NULL` در `Server.sql` + افشای `RowNumber` در ویوی `PlanState.sql`؛ `ServerEntity.MaxClients` + `PlanStateEntity.RowNumber`؛ CRUD (`ServerCrudApplication`/`SaveServerModel`/`ServerRowModel`، اعتبارسنجی ≥۱)؛ گیت در `ServerManagementService` (`GetEffectiveMaxClients`، `CountActiveClientsByRealm`، `LoadActivePlans` مشترک تقاضا/شمارش، `RealmCapacityState.{ActiveClients, EffectiveMaxClients, IsSelectableForAssignment}`، فیلتر `GetAvailableRealm`، آلارم `Low Capacity (clients)` ≥۹۰٪)؛ `RealmCapacityModel` سه فیلد جدید؛ فرم سرور: فیلد «سقف تعداد کاربر» فقط x-ui (`servers.component.*` + `management.json`)؛ تست‌ها: `ServerManagementServiceTest` (`GetAvailableRealm_XuiClientGateFull_*`، `GetAvailableRealm_TwoXuiServers_TheSmallerCapBinds`، `GetAvailableRealm_UncappedXuiServer_GateStaysOff`، `GetRealmsCapacityState_{UnrestrictedAccount_CountedInEveryRealm, StackedRenewals_CountedOnceInNewestPassingRealm, ExpiredNewestRenewal_CountsTheOlderPassingRow}`، `CheckUserServerBalance_ClientCount{At,Below}CapThreshold_*`)، `ServerCrudApplicationTest.CreateAndUpdate_MaxClientsRoundTrip` + ردیف صفر در ماتریس، `servers.component.spec.ts` |
| **جلسه‌ی ۲۰۲۶-۱۲-۱۳ (Docs/46 — بازسازی تاریخچه‌ی کوهورت مهاجرت + اجرای آلارم D14 + round-trip subId)** | `PlanApplication` stacking از `IPlanUsageReader` (D16 اصلاح شد)؛ فرمان `POST /api/plan/rebaseline-traffic` (`IXuiTrafficRebaseline`/`XuiTrafficRebaseline` + `GetByAccountIds`/`GetTrafficSums`)؛ آلارم `XUI-TRAFFIC-DIVERGENCE` در pass کامل (`FindTrafficDivergences`)؛ `XuiClientModel` فیلدهای `subId/tgId/flow/reset` + echo/تولید در `BuildClient`؛ تست‌ها: `RenewalStackingTest.MigratedXuiRenewal_*`، `XuiAccountSyncTest` (سه تست subId)، `XuiTrafficRebaselineTest` (۵ تست)، `XuiTrafficSyncTest.FindTrafficDivergences_*` — ریز فایل‌ها در [Docs/46](46-migration-traffic-rebaseline.md) §۳ |

> **به‌روزرسانی ۱۴۰۵/۰۹/۰۶ (T4-C)**: پیش‌فرض «ردیف با بالاترین `RowNumber` گذرنده» نادرست بود — `PlanState` یک‌ردیفی است (آخرین تمدید هر اکانت) و realm به `VpnAccount` تعلق دارد؛ شمارش = تعداد ردیف‌های فعال هر realm. افشای `RowNumber` در ویوی `PlanState.sql` و `PlanStateEntity.RowNumber` حذف شد (Docs/14 M52). از سه تست `GetRealmsCapacityState_*` این جلسه، `UnrestrictedAccount_CountedInEveryRealm` در بازکاری Docs/22 (حذف bucket-0) و `StackedRenewals_CountedOnceInNewestPassingRealm`/`ExpiredNewestRenewal_CountsTheOlderPassingRow` در M52 حذف شدند؛ `GetRealmsCapacityState_ActiveClient_CountedOnlyUnderItsRealm` پوشش شمارش را حفظ می‌کند.

## ۷. ترتیب باقی‌مانده

1. ~~**تأیید زنده‌ی سرورهای زیرساخت** (§۴)~~ — ✅ یک‌بار اجرا شد (۱۴۰۵/۰۷/۲۴؛ هر دو سرور ۱۴/۱۴ PASS بدون ری‌استارت Xray — رفتار restart-on-update و بقای ردیف email-keyed زیر چرخش UUID هم به‌صورت زنده تأیید شد؛ رکورد در سمت زیرساخت، ارجاع حذف شد — Docs/23). مسیر ثبت سرورها در پنل باز است؛ تأییدهای تکرارشونده از این پس فقط روی VM لوکال تستی (Docs/23).
2. ~~D1 رنیم `FreeRadius`→`RadiusDesk`~~ — ✅ اجرا شد (۱۴۰۵/۰۷/۲۴؛ ثبت اجرا در Docs/16 §D1).
3. T3/T4 + شاخه‌های فرانت (نمایش kind دیتاپلین؛ مخفی‌کردن دکمه‌ی پسورد برای x-ui تا D4 کامل شود).
4. ~~D4 کامل: تغییر قرارداد بازگرداندن credential مؤثر + چرخش UUID + throttle.~~ — ✅ اجرا شد (۲۰۲۶-۱۰-۱۶؛ ثبت کامل در Docs/16 §D4: قرارداد `Task<string>`، تولید UUID در دیسپچر، گارد realm مخلوط، throttle با ستون `Account.LastCredentialRotateTime` و `ManagementOptions.MinUuidRotationMinutes`، تحویل سه‌کاناله از طریق `VlessLinkService`/`config-info`/`download`/قالب ایمیل `VpnLinkEmail`).

## ۸. ارجاع‌ها

- تصمیمات جلسه‌ی قبل: [Docs/16-multi-server-panel.md](16-multi-server-panel.md) (D1–D4، بازهای T1–T5)
- طرح کلی x-ui: [Docs/13-xray-integration.md](13-xray-integration.md)
- الگوی dispatch: [Docs/06-radius-integration.md](06-radius-integration.md)
- اسکیمای محلی/ویو: [Docs/09-database.md](09-database.md)
- کدهای کلیدی: `Renewal.sql`/`TrafficData.sql` · `TotalPlanState.sql` · `XuiPanel/` · `ServerFeatureExtensions.cs` · `PlanUsageReader.cs` · `XuiTrafficAccounting.cs`
