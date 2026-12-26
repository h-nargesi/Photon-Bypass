# 43 — همگام‌سازی لحظه‌ای مصرف اکانت: تصمیمات

> **English summary**: Decision record for the on-demand (instant) usage sync of one VPN
> account, closing the completed items in `Archive/todo-done.md` — «بروز رسانی وضعیت اکنتها»
> and «در زمان تمدید xui هم مقدار حجم اضافه شد و هم مقدار حجم استفاده شده ریست شد»
> (session 2026-12-08). The stacking item is **not a
> defect**: the x-ui renewal push of the stacked quota **together with** the client-counter
> reset is the enforcement protocol (Docs/17 D12/D13/D16) — `(total = R + S, used = 0)` and
> `(total = T + S, used = U)` encode the same allowance, and the usage is deducted exactly
> once, in `StackRemainingTraffic`. **Superseded 2026-12-26 by Docs/50 D7 (as amended):** the
> counter is never reset and the push carries the current grant only,
> `total = live counter + the grant's remaining traffic`. The real gap is the **staleness of that stacking input**:
> it is only as fresh as the last successful worker poll. The nested "check account state
> before applying" note is therefore executed as
> "sync the account's usage right before the remaining is read" — **no behavioral branch**
> (D1): with a fresh input an exhausted plan clamps to zero + the new share and a plan with
> a remainder becomes R + S by itself. The refresh item becomes an explicit «به‌روزرسانی مصرف» button
> in the dashboard's plan card for the selected account only, never an automatic call on
> page load (D2). Scope is x-ui only; User Manager and RadiusDesk stub the ability (D3) and
> stay on the hourly sync. Architecture (D4): the ability is declared on the existing keyed
> sync interface (`IInfraSessionRadiusSyncService.Abilities` + `RefreshAccountTraffic`),
> stubbed by the planes that lack it and forwarded by the Domain dispatcher with a
> kind-agnostic outcome — nothing above Infrastructure names a data-plane kind, the frontend
> only sees a capability flag. Concurrency with the worker (D5): one in-process per-realm
> token around read + compute + write in **both** paths; the on-demand path waits at most
> `RefreshWaitSeconds` and then answers `Busy`, and never stamps the worker's realm
> throttle. Debounce by `Renewal.LastPollTime` (D6). The sole-writer rule of Docs/17 D11
> becomes "the `XuiTrafficSync` core with two callers" (D7). The settlement is fail-closed
> (D8); the dashboard endpoint is `POST /api/plan/refresh-plan-state` (D9).

منبع: قلم‌های «بروز رسانی وضعیت اکنتها» و «در زمان تمدید xui هم مقدار حجم اضافه شد…» در `Archive/todo-done.md` (جلسه ۲۰۲۶-۱۲-۰۸). سند اجرا: plan
`.kilo/plans/1796478090640-on-demand-traffic-sync.md`. پیاده‌سازی: ۲۰۲۶-۱۲-۰۸.

## ۱. زمینه — چرا

**نظر ثبت‌شده (قلم تمدید xui در `Archive/todo-done.md`):** «در زمان تمدید xui هم مقدار حجم اضافه شد و هم مقدار حجم
استفاده‌شده ریست شد. باید یکی از این دو انجام شود.»

**نقد:** x-ui سهمیه را فقط با جفت `(total, used)` تجمعیِ خودش می‌سنجد و API برای
*ست‌کردن* شمارنده ندارد (Docs/17، جدول probe). پنل برای گفتنِ «R بایت باقیمانده‌ای»
دو رمزگذاری هم‌ارز دارد:

| رمزگذاری | total | used | سهم مؤثر |
|---|---|---|---|
| پروتکل فعلی | R + S | 0 | R + S |
| «افزودن بدون ریست» | T + S | U | (T − U) + S = R + S |

مثال: پلن ۱۰۰G با ۶۰G مصرف و خرید ۵۰G ⇒ پنل ۹۰G می‌پوشد و شمارنده را صفر می‌کند؛ مشتری
۹۰G دارد (۴۰ باقیمانده + ۵۰ جدید)، نه ۱۵۰G. کسرِ مصرف دقیقاً یک‌بار در
`StackRemainingTraffic` انجام می‌شود. اگر پیشنهادِ «یکی از این دو» لفظاً اجرا شود
«پوش بدون ریست» به مشتری ۶۰G کم می‌دهد (کسر مضاعف) و «ریست بدون پوش تجمعی» دقیقاً همان
دوبخشیدنِ سهمیه‌ی مصرف‌شده است که Docs/17 D16 برای بستنش نوشته شد. هر دو سناریوی
زیرقلم‌های همان قلم تمدید xui در `Archive/todo-done.md` همین امروز با حساب انباشت ارضا می‌شوند (`RenewalStackingTest`).

**شکاف واقعی:** ورودیِ انباشت فقط تا آخرین poll موفق کارگر تازه است
(`XuiTrafficOptions.IntervalSeconds`، پیش‌فرض ۳۰۰ ثانیه؛ بی‌کران هنگام شکست کارگر).
پهنای باند روی x-ui اعمال نمی‌شود، پس مصرفِ آن بازه می‌تواند قابل‌توجه باشد و تمدید آن
را دوباره می‌بخشد. همین کهنگی، کارت وضعیت پلن داشبورد را هم کهنه نشان می‌دهد.

## ۲. تصمیم‌ها

### D1 — خط ۱۰ = «اول همگام‌سازی، بعد محاسبه»؛ بدون شاخه‌ی رفتاری ✅

در تسویه‌ی تمدید (`PlanApplication.RenewalCore`) درست قبل از خواندن وضعیت جاری، مصرف
اکانت از data-plane همگام می‌شود. **شاخه‌ی if/else ساخته نمی‌شود:** با ورودی تازه، پلن
تمام‌شده خودبه‌خود کلمپ صفر + سهم جدید و پلن دارای باقیمانده R + S می‌شود. جفت «پوش +
ریست» دست نمی‌خورد. تصمیم همچنان از حقیقت پنل خوانده می‌شود؛ همگام‌سازی فقط حقیقت پنل
را تازه می‌کند — برعکسِ خواندنِ آینه‌ی قابل‌ویرایشِ x-ui به‌عنوان ورودی تصمیم.

### D2 — خط ۵ = دکمه‌ی صریح در کارت وضعیت پلن ✅

دکمه‌ی «به‌روزرسانی مصرف» در کارت وضعیت پلن داشبورد مشتری، فقط برای اکانت انتخاب‌شده.
هیچ فراخوانی خودکاری هنگام بارگذاری صفحه نیست (هر بازدید یک لیست‌کشی x-ui + رقابت با
کارگر و مسیر تسویه).

### D3 — دامنه: فقط x-ui ✅

User Manager و RadiusDesk عضو را stub می‌کنند (`Abilities = None`، خروجی `Unsupported`).
خواندن ترافیک UM یک اسکن realm-محور و watermark-محور روی session هاست (Docs/27)، سنگین
و وابسته به literal تاریخِ نسخه‌حساس — به‌روزرسانی تک‌اکانتی آن کار باز است (§۷).

### D4 — توانایی روی اینترفیس keyed سرویس sync؛ نوع سرور از لایه‌های بالا پنهان ✅

قاعده: «توانایی data-plane روی همان اینترفیس keyed اعلام می‌شود؛ planeهای فاقد آن stub
می‌گذارند؛ لایه‌های بالا فقط از dispatcher می‌پرسند.»

| لایه | چه می‌بیند | چه کار می‌کند |
|---|---|---|
| فرانت | فقط `plan-info.supportsTrafficRefresh` | دکمه را فقط با فلگ نشان می‌دهد |
| Portal | هیچ | `POST /api/plan/refresh-plan-state` |
| Application | فقط `ISessionRadiusSyncService` (Domain) و outcome بی‌نوع | تسویه: `RefreshAccountTraffic(account)`؛ `GetDataPlaneInfo`: پرس‌وجوی قابلیت |
| Infrastructure | dispatcher | کلید sync سرور ⇒ عضو توانایی؛ نیست ⇒ `Unsupported` |
| XuiPanel | همه‌چیز | پیاده‌سازی: توکن per-realm، debounce، لیست‌کشی، هسته‌ی نویسنده |

`Application` فقط به `Domain` ارجاع دارد (`Application.csproj`)، پس این جدول با گراف
پروژه هم تحمیل می‌شود. وقتی UM بعداً توانایی را بگیرد فقط آداپتر UM تغییر می‌کند.

### D5 — هم‌زیستی با کارگر: توکن per-realm ✅

- یک توکن پروسسی per-realm (`xui-traffic-sync:{realmId}`، singleton
  `ResourceSynchronization`) دور «خواندن + محاسبه + نوشتن» در **هر دو** مسیر. کارگر بدون
  محدودیت منتظر می‌ماند؛ مسیر لحظه‌ای حداکثر `RefreshWaitSeconds` و بعد `Busy`.
- `Realm.LastTrafficSync` (`TryLockTrafficSync`) یک قفل ضدانباشتِ زمان‌محور است
  (`LockThresholdSeconds` = ۲۴۰)، نه mutex: cadence کارگر را نگه می‌دارد و فقط کارگر آن
  را می‌مهرد. مسیر لحظه‌ای هرگز آن را نمی‌مهرد — وگرنه کارگر آن realm را گرسنه می‌کند.
- فرض تک‌worker-process — همان فرضی که همه‌ی توکن‌های موجود (`user-manager-config:{id}`،
  توکن خواندن UM) بر آن‌اند.

### D6 — ضدالتماس با `Renewal.LastPollTime` ✅

`RefreshMinAgeSeconds` (پیش‌فرض ۳۰): اگر آخرین poll موفق اکانت جوان‌تر باشد خروجی `Fresh`
و هیچ فراخوانی راه دور انجام نمی‌شود. بدون state جدید؛ دکمه و دوبار-ثبت هر دو پوشش
داده می‌شوند (حداکثر ۲ لیست‌کشی در دقیقه به ازای هر اکانت).

> **Amended by [Docs/50](50-sequential-renewal.md) phase 6 (2026-12-24).** The freshness signal is
> `DataPlaneBinding.LastPollAt` (the anchor moved off `Renewal`, Docs/17 D6 as amended);
> `XuiTrafficSync.IsFresh` takes the newest of the binding's poll and the renewal's transitional
> column, so a poll by the previous release during the deploy window still debounces the button.
> Nothing else changes: still no new state, still the same `RefreshMinAgeSeconds` window.

### D7 — نویسنده‌ی یگانه (اصلاح Docs/17 D11) ✅

هسته‌ی `XuiTrafficSync` تنها نویسنده می‌ماند و دو فراخوان دارد: `Run` (کارگر) و
`RefreshAccount` (لحظه‌ای). هر دو از همان `Collect` می‌گذرند: یک تراکنش، ردیف‌های
TrafficData + ستون‌های Renewal، همان `XuiTrafficAccounting.Compute`، همان آلارم epoch.

### D8 — تسویه fail-closed ✅

در `RenewalCore`: `Busy` یا خطای آداپتر ⇒ `UserException` با پیام تلاش مجدد، **قبل از**
هر نوشته‌ای (کیف پول، History، renewal) — فاکتور معلق می‌ماند. `Unsupported`/`Fresh`/
`Refreshed` ادامه می‌دهند. فقط در تسویه، نه در estimate/issue (نقطه‌ی پول، تسویه است).
x-ui که پایین باشد تسویه به‌هرحال در مرحله‌ی پوش شکست می‌خورد؛ فقط پیام دوستانه‌تر می‌شود.

### D9 — endpoint داشبورد ✅

`POST /api/plan/refresh-plan-state` با بدنه‌ی `RefreshPlanStateRequest { AccountId }` (قرارداد POST
این ریپو، مثل `close-con`؛ DTO در `Backend/Portal/Requests/`) ⇒ همگام‌سازی + بازگشت
`PlanStateModel`. `Busy` ⇒ `UserException` («چند ثانیه بعد دوباره تلاش کنید.»)؛ `Unsupported`
⇒ وضعیت جاری بدون همگام‌سازی. دسترسی مثل `plan-state` (`LoadJobContextAsync(accountId)`).

### D10 — حدود پذیرفته‌شده ✅

1. بازه‌ی چندثانیه‌ای بین خواندن آمار و ریست شمارنده در تسویه (ذاتی؛ ناهم‌اتمی بین دو
   سیستم).
2. UM/RadiusDesk روی همگام‌سازی ساعتی می‌مانند.
3. کارگر فقط اولین سرور x-ui هر realm را می‌خواند — مسیر لحظه‌ای همین را به ارث می‌برد.
4. نمایش `used = 0` در پنل x-ui می‌ماند (طراحی است؛ مصرف مرجع در پنل است).
5. تعامل نادر کارگر ⇄ تسویه: اگر کارگر بلافاصله بعد از refresh شروع کند و خواندنش روی
   ردیف renewal تازه‌درج‌شده‌ی تراکنش باز تسویه بلوکه شود، کارگر چند ثانیه (مدت پوش)
   توکن را نگه می‌دارد و refreshهای بعدی در آن چند ثانیه `Busy` می‌شوند.

## ۳. قرارداد کد

```csharp
// Domain — outcome بی‌نوع؛ صفر عمداً «ادامه بده» است (mock سست همان را برمی‌گرداند)
public enum TrafficRefreshOutcome { Unsupported = 0, Refreshed = 1, Fresh = 2, Busy = 3 }

// Domain — dispatcher
public interface ISessionRadiusSyncService
{
    bool SupportsTrafficRefresh(ServerEntity server);
    Task<TrafficRefreshOutcome> RefreshAccountTraffic(VpnAccountEntity account);
    // … اعضای موجود
}

// Infrastructure — توانایی روی اینترفیس keyed موجود (الگوی GetFirstAuthEndTimes)
[Flags] public enum DataPlaneAbility { None = 0, AccountTrafficRefresh = 1 }

public interface IInfraSessionRadiusSyncService
{
    DataPlaneAbility Abilities { get; }
    Task<TrafficRefreshOutcome> RefreshAccountTraffic(ServerEntity radius, VpnAccountEntity account);
    // … اعضای موجود
}
```

| خروجی | معنا | تسویه | داشبورد |
|---|---|---|---|
| `Refreshed` | از سرور خوانده و نوشته شد | ادامه | وضعیت تازه |
| `Fresh` | آخرین poll جوان‌تر از `RefreshMinAgeSeconds` | ادامه | وضعیت جاری |
| `Busy` | توکن realm در مهلت آزاد نشد | `UserException` | `UserException` |
| `Unsupported` | data-plane توانایی ندارد (UM/RadiusDesk) | ادامه | وضعیت جاری، بدون sync |

پیام‌ها:

- تسویه: «به‌روزرسانی اطلاعات مصرف حساب در حال حاضر ممکن نیست؛ لطفاً چند لحظه بعد دوباره
  تلاش کنید.»
- داشبورد، مشغول: «چند ثانیه بعد دوباره تلاش کنید.» (همان متن `ReadToken` در UM)
- داشبورد، خطا: «به‌روزرسانی وضعیت مصرف در حال حاضر ممکن نیست؛ لطفاً بعداً تلاش کنید.»

گزینه‌ها (`XuiTrafficOptions`، بدون تغییر دیتابیس): `RefreshMinAgeSeconds` = ۳۰ و
`RefreshWaitSeconds` = ۱۵.

## ۴. پیاده‌سازی

| محل | تغییر |
|---|---|
| `XuiPanel/Application/XuiTrafficSync.cs` | `ResourceSynchronization`، `TrafficSyncTokenPrefix`، توکن در `Run`، `Collect(server, now, only)`، `RefreshAccount` |
| `XuiPanel/Application/SessionRadiusSyncXuiService.cs` | `Abilities = AccountTrafficRefresh`؛ forwarding به `IXuiTrafficSync.RefreshAccount` |
| `Infrastructure/Services/SessionRadiusSyncService.cs` | `FindSync` بی‌صدا، `SupportsTrafficRefresh`، `RefreshAccountTraffic` |
| `MikrotikRadius` / `RadiusDesk` session sync | stub: `None` / `Unsupported` |
| `Domain/Management/Model/DataPlaneInfoModel.cs` + `ServerManagementService.GetDataPlaneInfo` | `SupportsTrafficRefresh` از dispatcher — بدون شاخه‌ی kind |
| `Application/Plan/PlanApplication.cs` | `EnsureFreshTraffic` (مشترک) + `EnsureFreshTrafficForSettlement` در `RenewalCore`، `RefreshPlanState`، فلگ در `GetPlanInfo` |
| `Portal/Requests/RefreshPlanStateRequest.cs` + `Portal/Controllers/PlanController.cs` | `POST refresh-plan-state` (بدنه‌ی `AccountId`) |
| فرانت | `PlanInfo.supportsTrafficRefresh`، `DashboardService.refreshPlanState`، دکمه‌ی کارت پلن، `dashboard.balance.refresh` |

## ۵. تست‌ها

- `XuiTrafficRefreshTest` (Facts/Xui): فقط اکانت هدف نوشته می‌شود؛ poll تازه یا اکانت بدون
  renewal ⇒ `Fresh` بدون خواندن راه دور؛ بدون ردیف آمار ⇒ `Refreshed` بدون نوشتن؛ توکن
  گرفته ⇒ `Busy`؛ شکست نوشتن ⇒ تغییر هیچ؛ هرگز `TryLockTrafficSync` صدا نمی‌شود؛ `Run` پشت
  توکن منتظر می‌ماند.
- `SessionTrafficRefreshDispatchTest` (Facts/Radius): قابلیت true/false به‌ازای نوع سرور،
  بدون لاگ خطا؛ realm بدون توانایی ⇒ `Unsupported` بدون خواندن؛ realm دارای توانایی ⇒
  می‌رسد به آداپتر؛ pin «همان سروری که `Run` انتخاب می‌کند».
- `SettlementTrafficRefreshTest` (Facts/Application): ترتیب (sync قبل از اولین خواندن
  plan-state و اثرش روی `CumulativeTrafficLeft`: ۵ باقیمانده + ۲۵ = ۳۰ نه ۴۵)؛ `Busy`/خطا
  ⇒ `UserException` بدون هیچ نوشته‌ای (کیف پول، renewal، پوش radius)؛ `Unsupported` و
  outcome تنظیم‌نشده ⇒ تسویه مثل قبل؛ `RefreshPlanState` در سه حالت.
- `ServerManagementServiceTest`: `SupportsTrafficRefresh` برای realm x-ui true و برای
  realm User Manager false (از dispatcher، نه از kind).
- specهای `dashboard.component`: دکمه فقط با فلگ و بدون فراخوانی خودکار؛ کلیک ⇒ POST با
  `accountId`، جایگزینی کارت و reload نشست؛ کلیک دوباره نادیده؛ خطا ⇒ کارت دست‌نخورده.
- ماتریس: [Docs/18 §۴](18-test-coverage.md).

## ۶. مراجع

- Docs/17 D6/D10/D11/D12/D13/D16 — مدل ترافیک و enforcement (اصلاح‌شده با D7 اینجا).
- Docs/27 — چرا خواندن تک‌اکانتی UM در این دامنه نیست.
- Docs/32 — سطح‌بندی خطا (`UserException` پیام کاربر را نشان می‌دهد).
- Docs/38 — الگوهای CoreUI برای دکمه‌ی کارت.

## ۷. کارهای باز

- **به‌روزرسانی تک‌اکانتی User Manager** — خواندن session های یک نام‌کاربری از watermark
  (فیلتر نام‌کاربری + `started`)، با تأیید روی VM (فیلتر تاریخ روی 7.20.6 چیزی
  برنمی‌گرداند — Docs/27 F5). تا آن موقع دکمه‌ی داشبورد برای اکانت‌های UM نمایش داده
  نمی‌شود (قابلیت = `Unsupported`).
- **جابه‌جایی شاخه‌های kind-محور موجود در Application به مدل قابلیت D4** —
  `GetDataPlaneInfo` (سه فلگ قدیمی)، `PlanUsageReader.LoadXuiRenewal`،
  `EnsurePlanSupportedByRealm`، `ServerConnectionTester.ResolveServiceProbe`. در این
  جلسه عمداً انجام نشد.
