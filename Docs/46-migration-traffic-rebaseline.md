# Docs/46-migration-traffic-rebaseline.md — بازسازی تاریخچه‌ی ترافیک کوهورت مهاجرت x-ui

> **English summary**: Decision record for the 2026-12-07 migration cohort's traffic-data hole and its fallout. The migration seeded `Renewal` columns (`TrafficUsed`/`LastSeenCounter`/`CumulativeTrafficLeft`) straight from the old world **without writing any `TrafficData` rows**, so `TotalPlanState`'s band math — whose input is the TrafficData delta sum — showed inflated or NULL `TrafficLeft`, and the renewal **stacking** (which read that view) re-granted consumed quota on all 7 post-migration purchases (~331 GB total; 131 further accounts exposed). Decided: **D1** the stacking's traffic-remaining input moves to `IPlanUsageReader` (the per-data-plane decision source — amends Docs/17 D16); **D2** a one-time admin re-baseline (`POST /api/plan/rebaseline-traffic`, dry-run by default) writes the deficit as ONE synthetic legacy row per account behind the realm token, with per-cohort formulas; **D3** the over-granted purchases: recommended to accept the grant and align `CumulativeTrafficLeft` to the quota x-ui enforces (`align` flag — owner decision, open); **D4** the collector's full pass now executes Docs/17 D14's divergence alarm (`XUI-TRAFFIC-DIVERGENCE`, legacy rows excluded); **D5** `XuiClientModel` round-trips `subId`/`tgId`/`flow`/`reset` — x-ui's updateClient replaces the stored client with the payload's object, so every field the panel does not carry is wiped (26+27 live clients had already lost their `subId` to the sweep's disable).
>
> Investigation record (read-only forensics on the restored production DB + vm06/vm08): the session log of 2026-12-13; the push evidence (ms-exact expiries, counter resets, `TrafficUsed == counter`) proves all four VM08/VM06 pushes landed, while the intact `subId`s and quota corrections point to later manual x-ui edits — unconfirmed by the owner (open item).
>
> — **کد اجرا شد (۲۰۲۶-۱۲-۱۳):** D1/D2/D4/D5 + تست‌ها؛ D3 منتظر تصمیم مالک و اجرای فرمان است.

ادامه‌ی مستقیم [Docs/17](17-xui-traffic.md) (D5/D8/D14/D16) و [Docs/43](43-on-demand-traffic-sync.md) (D5/D8). همه‌ی file:line های این سند در جلسه‌ی ۲۰۲۶-۱۲-۱۳ بازبینی شده‌اند.

## ۱. زمینه — حفره‌ی داده و پیامدها

مهاجرت ۲۰۲۶-۱۲-۰۷ (خارج از ریپو، بدون سند تصمیم) ۳۸۰ renewal «Converted» ساخت: ستونهای `TrafficUsed`/`LastSeenCounter` = شمارنده‌ی دنیای قدیم، `CumulativeTrafficLeft` = سهمیه‌ی قدیم، انقضا و محدودیت‌ها — **بدون هیچ ردیف TrafficData** و بدون دست زدن به x-ui. اینواریانت D5 («مجموع TrafficData == مصرف واقعی») شکست و سه علامت تولید شد:

1. **TrafficLeft متورم** برای ۱۳۱ اکانتِ هنوز-تمدید-نشده (جمع مصرف seed شده ~۴.۱TB برای stacking نامرئی است — VM06+VM08)؛
2. **TrafficUsed/TrafficLeft/LastConnectTime = NULL** برای ۷ اکانی که جمع TrafficData حتی به ابتدای باند آخر نمی‌رسد (نمونه‌ی کاوش‌شده: `ahmadrezam.sg.net`)؛
3. **بیش‌اعطای stacking:** هر ۷ خرید پس از مهاجرت روی «باقیمانده‌ی شبح‌گونه‌ی کامل» انبار شد (~۳۳۱GB اضافه).

نکته‌ی تلخ: ستونهای D14 در لحظه‌ی همه‌ی خریدها **درست بودند** (مثلاً 4.14GB واقعی در برابر 40GB ویو) — `StackRemainingTraffic` (`PlanApplication`) از ویو می‌خواند، نه از `IPlanUsageReader`. VM04 (realm 1) سالم است: Convertedهای آن بدون TrafficUsedِ seed شده و بدون محدودیت ترافیک‌اند و تاریخچه‌ی TrafficData واقعاً مهاجرت شده — نیازی به بازسازی ندارد.

پیشگیری (ثبت درس): چهار لایه هر کدام کافی بود — طراحی (stacking از D14 عبور نکرد)، مهاجرت (ردیف legacy ننوشت)، پایش (آلارم واگرایی D14 اجرا نشده بود — مورد D4 همین را می‌بندد)، عملیات (اصلاح علامت روی x-ui بدون گزارش علت).

## ۲. تصمیم‌ها

### D1 — ورودی stacking تمدید از منبع تصمیم per-dataplane ✅ (اصلاح Docs/17 D16)

در `PlanApplication.Renewal`، بعد از `EnsureFreshTrafficForSettlement` (Docs/43 D8 — تازگی را تضمین می‌کند)، مقدار باقیمانده‌ی ترافیکِ `StackRemainingTraffic` از `IPlanUsageReader.GetUsage` تأمین می‌شود: realmهای x-ui → ستونهای Renewal (`CumulativeTrafficLeft − TrafficUsed`)، بقیه → همان ویو (رفتار Radius خنثی). زنجیره‌ی fallback داخل helper: `usage_remaining ?? TrafficLeft(ویو) ?? TrafficLimit` و گارد `has_current_plan` روی state ویو می‌ماند (تفکیک «بدون پلن» از «پلن نامحدود» — خواننده این دو را با NULL نمی‌بیند). محورهای غیرترافیکی (انقضا/`ActivationDate`/`SimultaneousUser`) از `current_state` فعلی می‌مانند. `PlanPurchase.Quote` تغییری نمی‌خواهد (فقط محورهای محدودیت پلن فعلی را می‌خواند، نه باقیمانده را).

### D2 — فرمان یک‌باره‌ی بازسازی (`POST /api/plan/rebaseline-traffic`) ✅

`IXuiTrafficRebaseline` (قرارداد در Domain، پیاده‌سازی `XuiTrafficRebaseline` در XuiPanel؛ endpoint ادمین‌فقط روی `PlanController` با `dryRun=true` پیش‌فرض). به‌ازای هر اکانتِ دارای renewal در realmهای x-ui:

- **کوهورت A** (آخرین renewal همان Converted است): ردیف legacy با `D = TrafficUsed − SUM(TrafficData بدون legacy)` → جمع ویو == ستونها == شمارنده‌ی x-ui.
- **کوهورت B** (دارای renewal دوم — ۷ اکانت، فقط با `align`): `CumulativeTrafficLeft := total فعلی x-ui` و `D = Σ(TrafficLimitها) − total + (TrafficUsed − SUM)` — جزء آخر هر رشدِ poll-نشده را دقیقاً جذب می‌کند؛ **TrafficUsed هرگز بازنویسی نمی‌شود** (اینواریانت آلارم D4 + دوبارشمردن دلتاها).
- ردیف: `SessionId = xui:{account}:{renewal}:legacy` (یکتا زیر UK؛ idempotency)، `NasId` = سرور فعلی realm، تاریخ = یک روز قبل از `Renewal.Created` (چارت: یک توده‌ی legacy — الگوی D8؛ ساعتِ sweep عملاً همان امروز می‌ماند)، تفکیک DataIn/DataOut با نسبت up/down زنده.
- اجرا پشت توکن `xui-traffic-sync:{realmId}` (Docs/43 D5)، هر اکانت در یک تراکنش، لاگ حسابرسی per account، گزارش کامل به پاسخ endpoint.
- گاردها: باند نامحدود → skip؛ کلاینت غایب → skip (`no-x-ui-client`)؛ ناهم‌خوانی شکلِ سهمیه (نامحدود/محدود) → skip «نیازمند نگاه انسانی». **پس از اجرا** (اثرهای خواسته‌شده): بج «اتمام پلن» اکانت‌های واقعاً تمام‌شده روشن می‌شود، `LoadActivePlans` باقیمانده-صفرها را از تقاضای ظرفیت حذف می‌کند، و `LastConnectTime` ویو به تاریخ ردیف legacy می‌رود.

### D3 — تکلیف ۷ خرید بیش‌اعطا شده (تصمیم باز، توصیه: پذیرش + هم‌ترازی)

پیشنهاد: پذیرش اعطا (سرویس داده شده؛ برگرداندن سهمیه‌ی مصرف‌شده مستلزم مذاکره/بدهی است) + هم‌ترازی پنل با آنچه x-ui اجرا می‌کند — همان فلگ `align` (خود فرمان، پس از dry-run و تأیید گزارش). گزینه‌ی رد‌شده: بازنویسی استک درست + اصلاح x-ui + قبض. **نیازمند تأیید مالک.** (شواهد: ۶ از ۷ سهمیه‌ی x-ui به مبالغ پرداختی برگشته‌اند — ظاهراً ویرایش دستی؛ expiry/limitIp هنوز مقادیر push شده‌ی پنل‌اند.)

### D4 — آلارم واگرایی ویو/ستون‌ها ✅ (اجرای بند D14)

در pass کامل کارگر (`XuiTrafficSync.Collect` با `only == null`)، بعد از commit: `GetTrafficSums(accounts, "legacy")` (ردیفهای legacy مستثنا — offset تحریم‌شده) در برابر `Renewal.TrafficUsed` تازه‌نوشته؛ واگرایی → `Log.Error("XUI-TRAFFIC-DIVERGENCE", …)`. فقط از داده‌ی خود پنل — خواندن اضافه از x-ui ندارد. بازگشتِ همین incident (epoch دستی/restore/مهاجرت بعدی) از اولین pass کشف می‌شود. منطق در `FindTrafficDivergences` جدا و تست‌پذیر است.

### D5 — round-trip فیلدهای اشتراک x-ui ✅

قرارداد (سورس alireza0 v1.14.0): `updateClient` کلاینتِ payload را **جایگزین** کلاینتِ settings می‌کند (raw map، نه merge) و آمار با email کلید می‌خورد — پس هر فیلدی که payload نداشته باشد پاک می‌شود. `XuiClientModel` فیلدهای `subId/tgId/flow/reset` را می‌گیرد (round-trip مسیرهای patch: Disable/Activate/ChangeVpnPassword خودکار درست)؛ `BuildClient` در مسیر update مقادیر زنده را echo می‌کند و در AddClient یک `subId` تصادفی ۱۶کاراکتری [a-z0-9] تولید می‌کند (ترمیمِ ۲۶+۲۷ کلاینتی که sweep قبلاً پاک کرده بود). شواهد پاک‌شدگی: سرشماری فقط-خواندنی vm06/vm08 (۲۶ و ۲۷ کلاینت بدون subId، همه‌ی غیرفعال).

## ۳. اجرا و تست

| کار | فایل‌ها |
| --- | --- |
| D1 | `Application/Plan/PlanApplication.cs` (`Renewal` + `StackRemainingTraffic`) |
| D2 | `Domain/Plan/IXuiTrafficRebaseline.cs` (جدید)، `XuiPanel/Application/XuiTrafficRebaseline.cs` (جدید)، `Domain/Plan/IRenewalRepository.cs` + `Infrastructure/Repository/RenewalRepository.cs` (`GetByAccountIds`)، `Domain/Plan/ITrafficDataRepository.cs` + `Infrastructure/Repository/TrafficDataRepository.cs` (`GetTrafficSums`)، `XuiPanel/ServiceFactory.cs`، `Application/Plan/IPlanApplication.cs` + `PlanApplication.cs`، `Portal/Controllers/PlanController.cs` |
| D4 | `XuiPanel/Application/XuiTrafficSync.cs` (`FindTrafficDivergences` + فراخوان در Collect) |
| D5 | `XuiPanel/WebService/XuiClientModel.cs`، `XuiPanel/Application/XuiEncoding.cs`، `XuiPanel/Application/AccountRadiusSyncXuiService.cs` |
| تست‌ها | `RenewalStackingTest` (MigratedXuiRenewal_StacksFromTheRenewalColumnsNotTheView)، `XuiAccountSyncTest` (سه تست subId: echo/heal/generate)، `XuiTrafficRebaselineTest` (جدید — ۵ تست: dry-run، درج idempotent، align، بدون align، کلاینت غایب)، `XuiTrafficSyncTest` (FindTrafficDivergences_ReportsOnlyAccountsBehindTheirRenewalColumns)، mockها (`RenewalRepositoryMoq.GetByAccountIds`، `TrafficDataRepositoryMoq.GetTrafficSums`، `XuiApiMoq.Clone` فیلدهای جدید) |
| ترتیب اجرای عملیاتی | D1 (کد، قبل از هر تمدید بعدیِ ۱۳۱ اکانت) → D5 → D2 (cohort A؛ cohort B پس از تأیید D3) → D4 پس از D2 |

وضعیت تست در لحظه‌ی ثبت: `dotnet build` سبز؛ tier غیر-VM کامل ۱۲۵۷/۱۲۵۷ ✓؛ tier کامل Xui (شامل VM لوکال) ۱۹۷/۱۹۷ ✓.

## ۴. موارد باز

1. **D3 (تصمیم مالک):** پذیرش اعطا + `align` روی ۷ اکانت، یا بازنویسی استک درست — پس از تأیید، فرمان D2 با `align` اجرا و نتیجه در همین سند ثبت شود.
2. **تأیید منبع اصلاح‌های x-ui:** آیا ویرایش‌های سهمیه/انقضای ۶ کلاینت دستی بوده‌اند؟ (برای بستن ردیابی incident.)
3. **شکاف قوی‌سازی (ثبت‌شده، خارج از دامنه):** اگر کلاینتِ x-ui حذف شده باشد، `RefreshAccount → Collect` بی‌صدا هیچ نمی‌نویسد ولی `Refreshed` برمی‌گرداند — `IsFresh` سنِ LastPollTime را می‌سنجد نه وجود کلاینت را.
4. **اجرای عملیاتی D2 روی سرورهای زنده** (پس از انتشار): ساعت کم‌بار، ابتدا dry-run و مرور گزارش، سپس اجرا — و سپس D4 فعال می‌شود.
