# ایده ۷ — first-auth (شروع با اولین اتصال) + مهلت فعال‌سازی — Plan اجرا

> سند تصمیم آینده: **Docs/39-first-auth-activation-deadline.md** (الگوی Docs/28–30). همه‌ی تصمیم‌های محصولی زیر با مالک قطعی شده‌اند؛ جزئیات فنی با کد cross-check شده‌اند.

## هدف

پلن first-auth پنجره‌ی زمانی‌اش با اولین اتصال موفق کاربر شروع می‌شود (RouterOS User Manager: `starts-when=first-auth`). پنل در تسویه `Renewal.ExpirationDate` = **مهلت فعال‌سازی** می‌نویسد (deadline واقعی، نه تخمین)؛ RouterOS انقضای واقعی را اعمال می‌کند و job ساعتی مقدار واقعی را از `end-time` ردیف `/user-manager/user-profile` بازمی‌خواند و renewal را یک‌بار تصحیح می‌کند. اکانتِ هرگز-فعال‌نشده با عبور مهلت، وارد چرخه‌ی رهاشدگی **موجود** می‌شود (بدون کد اجرایی جدید).

## تصمیمات (Docs/39 D1–D12)

- **D1 — مقدار اولیه**: `ExpirationDate = LaterOf(now, current_expiry) + ActivationDeadlineDays` (تمدید: مهلت از پایان پلن جاری؛ خرید اول: از الان). تصحیح یک‌بار پس از اولین auth: `ExpirationDate = end_time`، `ActivationDate = end_time − TimeLimitInDays`.
- **D2 — روی پلن**: `PricingPlan.StartsOnFirstAuth BIT NOT NULL DEFAULT 0` + `PricingPlan.ActivationDeadlineDays SMALLINT NULL`؛ CHECK `StartsOnFirstAuth = 0 OR ActivationDeadlineDays BETWEEN 1 AND 365`؛ فرم ادمین با پیام دوستانه قبل از CHECK (الگوی Docs/33).
- **D3 — مسیر پرچم**: plan → `PlanQuote` (host-stamped، **غیر `required`** — قرارداد اسکریپت‌های موجود Roslyn نمی‌شکند؛ مثل `PlanId`) → `Invoice.QuoteStartsOnFirstAuth/QuoteActivationDeadlineDays` (Docs/29: تسویه دوباره محاسبه نمی‌کند) → `PurchaseLimits` → `Renewal.FirstAuth + ActivationDate`. `PurchaseAction` فقط مسیریابی می‌ماند.
- **D4 — نام پروفایل**: پسوند `-fa` (Docs/37 D1/D3): `profile-{traffic}B-{days}d-{rate}M[-{burst}M]-fa` با `StartsWhen = FirstAuth`؛ همان `Validity` و limitation-assignment های name-keyed؛ زیر قفل `user-manager-config:{radius.Id}` (Docs/37 D5). پروفایل‌های assigned موجود دست نمی‌خوانند. `NameForUsers` پسوند `", starts on first use"`.
- **D5 — تمدید/تخمین روی pending رد می‌شود**: «پلن شما هنوز شروع نشده؛ ابتدا اتصال برقرار کنید» — در issue (`Renewal`/`Estimate` بعد از خواندن PlanState) + دفاعی در `RenewalCore` قبل از debit. (تنها renewal آخرِ اکانت می‌تواند pending باشد — D5 این را ساختاری تضمین می‌کند.)
- **D6 — اجرای مهلت توسط sweep موجود**: کد اجرایی جدید لازم نیست. ثبت در سند: خط زمانی مؤثر (مهلت ≥ ۴۰ روز → حذف مستقیم در اولین sweep؛ مهلت ۳۰ روزه → غیرفعال ~روز ۳۰، حذف روز ۴۰ از `VpnAccount.Created`)، مرز نرم ~۱ ساعته، احیای Docs/31 شیر اطمینان. رفع متن کهنه‌ی «دو ماه» (`AccountMonitoringService.cs:111` — ناهماهنگی pre-existing با ثابت ۷ روز).
- **D7 — تصحیح idempotent**: نویسنده‌ی دوم `ExpirationDate` = job ساعتی؛ فقط وقتی `ActivationDate IS NULL` و `end-time` دیده شد؛ تراکنش per-batch. اصلاح Docs/17 D16 در Docs/39.
- **D8 — گیت‌های نمایش/هشدار هنگام pending**: predicate جدید `ActivationPending` (has_plan && FirstAuth && ActivationDate IS NULL)؛ `IsExhausted` پارامتر pending می‌گیرد (display-only است؛ sweep شرط inline خودش را دارد — جدا باقی می‌ماند)؛ `NotifSendServices` pending را skip می‌کند (هشدار زمان بی‌معناست). Badge: «شروع نشده» (حالت ششمِ derived) بر «اتمام پلن» مقدم است تا وقتی status = Active. `RemainsTitle` هنگام pending = «شروع با اولین اتصال» (+ تاریخ مهلت).
- **D9 — x-ui**: (الف) فیلتر لیست: `Plans()` پلن‌های fa را برای realm با دیتاپلین xui حذف می‌کند (کاربر اصلاً انتخاب نمی‌کند)؛ (ب) گارد post-quote در `PlanApplication` (quote محاسبه‌ی خالص است؛ گارد قبل از `IssuePlanInvoice` — `GetDataPlaneInfo(realm).Kind == Xui` → `UserException`)؛ (ج) throw دفاعی در `AccountRadiusSyncXuiService.SyncUserAndActive` (الزام صریح ایده). منفی `expiryTime` عمداً استفاده نمی‌شود.
- **D10 — probe قبل از schema** (فاز ۰).
- **D11 — گارد قرارداد**: quote با `StartsOnFirstAuth && Days == null` → `UserException` (fa بدون پنجره‌ی زمانی متناقض است)؛ دفاعی مشابه در تسویه.
- **D12 — عنوان پلن**: `GetPlanTitle` (روی `IRenewalEntity` — هر دو entity ستون را می‌گیرند) پسوند «(شروع با اولین اتصال)» — فاکتور/History/کیف پول خوانا.

## زنجیره‌ی داده (ستون‌های جدید)

```
PricingPlan(StartsOnFirstAuth, ActivationDeadlineDays)
  → PricingPlanChoice/PlanChoiceModel (کارت خرید: برچسب)
  → PlanQuote(StartsOnFirstAuth, ActivationDeadlineDays) [host-stamped]
  → Invoice(QuoteStartsOnFirstAuth, QuoteActivationDeadlineDays)
  → PurchaseLimits → Renewal(FirstAuth, ActivationDate)
  → TotalPlanState → PlanState (viewها، ستون‌های جدید از renewal)
  → GetAccountsOverview(SQL) → UserAccountOverviewModel → UserVpnAccountModel(ActivationPending)
  → account-status.ts(activationPending → «شروع نشده»)
```

## فازهای اجرا (کامیت‌های خرد موضوعی — الگوی AGENTS.md)

### فاز ۰ — probe روی VM تست (فقط `Backend/Tests/`)
الگوی Docs/27 §9 (خروجی `PROBE-FA |`، cleanup در finally، هر دو نسخه 7.20.6 و 7.21.4):
1. انتساب fa profile → `end-time` خالی می‌ماند تا اولین auth؛ مقادیر `state` ثبت شود.
2. `FakeNas` Accounting-Start → پروفایل فعال → `end-time = started + validity`.
3. **binding خودکار `DateTime?` برای `end-time` در tik4net** (تست موجود فقط NotNull لیست را چک می‌کند، نه مقدار) — اگر parse نشد: property → `string` + parse با فرمت RouterOS.
4. فیلتر API بر اساس `user` (نه تاریخ — باگ 7.20.6، Docs/27 F5) کار می‌کند.
5. رفتار انتساب دوم user-profile و ردیف‌های orphan بعد از RemoveUsers.

### فاز ۱ — سند تصمیم + Schema
- `Docs/39-first-auth-activation-deadline.md` (D1–D12 + اصلاح ارجاع Docs/17 D16).
- `Database/LocalDatabase/PricingPlan.sql`: ستون‌ها + CHECK داخل CREATE TABLE + بلوک guard یک‌باره (`COL_LENGTH`)؛ `Invoice.sql`: `QuoteStartsOnFirstAuth BIT NULL`, `QuoteActivationDeadlineDays SMALLINT NULL` (الگوی QuoteBurst، Docs/37)؛ `Renewal.sql`: `FirstAuth BIT NOT NULL DEFAULT 0`, `ActivationDate DATETIME NULL`.
- `TotalPlanState.sql` + `PlanState.sql`: افشای `FirstAuth`/`ActivationDate` (CREATE OR ALTER — idempotent).
- Entityها: `PricingPlanEntity`، `InvoiceEntity`، `RenewalEntity` + `IRenewalEntity`، `PlanStateEntity`، `UserAccountOverviewModel` (`UserOverviewModel.cs`).

### فاز ۲ — Application: quote → صدور → تسویه
- `PlanQuote.cs`: دو property غیر-`required` (`bool StartsOnFirstAuth`, `short? ActivationDeadlineDays`) — قرارداد اسکریپت دست نمی‌خورد.
- `PlanPurchase.cs`: `Quote` مهر می‌زند (`package with { … }`) + گارد D11؛ `PricingPlanChoice` + `GetForPurchase` (SQL ستون جدید).
- `PlanApplication`: فیلتر لیست xui (D9-الف) + گارد post-quote (D9-ب) + رد pending در `Renewal`/`Estimate` (D5) + گارد تسویه؛ فرمول D1 در `RenewalCore`/`PurchaseNewAccount` + `renew.FirstAuth`؛ `PurchaseLimits` گسترش (legacy بدون fa) + گارد D11 تسویه؛ `IssuePlanInvoice` snapshot دو ستون جدید (`BillingApplication.cs:100`)؛ `GetPlanTitle` پسوند D12؛ `RemainsTitle`/`GetPlanState` متن pending (D8)؛ ایمیل `NotifyRenewalSuccess` متن fa («با اولین اتصال فعال می‌شود؛ مهلت تا …»).

### فاز ۳ — آداپتورها
- `UserManagerHelper.GetProfile/CheckProfile(days, traffic, rate, burst, startsWhen)`: نام `-fa` + `StartsWhen = FirstAuth`؛ `AccountRadiusSyncUserManagerService.SyncUserAndActive` پرچم را پاس دهد.
- `AccountRadiusSyncXuiService.SyncUserAndActive`: `UserException` (D9-ج).

### فاز ۴ — حلقه‌ی بازخوانی (تصحیح)
- `IInfraSessionRadiusSyncService` متد جدید `GetUserProfileEndTimes(radius, usernames)` → `(Username, Profile, EndTime, State)` فقط ردیف‌های دارای end-time (فیلتر per-username `?user=`؛ batch کوچک است). پیاده‌سازی UM؛ read-token مثل `GetTrafficData`.
- دیسپچر `SessionRadiusSyncService`: متد realm-per-call (الگوی `GetActiveConnections`: realm_id → `GetActiveRadiusInRealmOrAll` → RunJob؛ سرورهای غیر-UM skip).
- سرویس جدید `Application/Plan/FirstAuthActivationSync.cs` + ثبت Lazy در `Application/ServiceFactory.cs`: `IRenewalRepository.GetPendingFirstAuth()` (آخرین renewal هر اکانت: `FirstAuth=1 AND ActivationDate IS NULL`، join `VpnAccount` برای Status=Active و RealmId) → گروه per realm → خواندن → تراکنش: نوشتن `ActivationDate`/`ExpirationDate` + لاگ تعداد.
- `JobInterval`: فراخوانی جدا بعد از `UpdateTrafficData` داخل try/catch خودش (الگوی خط ۲۶–۳۳).

### فاز ۵ — گیت‌های نمایش + فرانت کاربر
- `PlanStateBusiness`: `IsActivationPending(has_plan, first_auth, activation_date)`؛ `IsExhausted(…, bool activation_pending)` — دو call-site: `TargetModel.cs:59`، `UserManagementApplication.cs:121`.
- `NotifSendServices`: skip pending.
- `VpnAccountRepositoryMoq`: overview با ستون‌های جدید؛ `UserVpnAccountModel.ActivationPending`.
- فرانت: `user-info.ts`/`user-row.ts` (`activationPending?`)؛ `account-status.ts`: `AccountStatusLike.activationPending` + شاخه‌ی Active+pending → `{ key: 'plan-pending', color: 'info' }` (قبل از planExhausted) + کلیدهای ترجمه (`management.users.status.plan-pending` = «شروع نشده») + specs (الگوی `users.component.spec.ts:368-376`)؛ برچسب «شروع با اولین اتصال» روی کارت پلن (`PlanChoiceModel.StartsOnFirstAuth`) و فرم/تخمین؛ `accountSummary`/tooltip برای pending.

### فاز ۶ — CRUD ادمین پلن
- `PricingPlanApplication` (+ Portal requests/models): فیلدها + اعتبارسنجی دوستانه (D2)؛ تستر محاسبه‌گر دست نمی‌خورد (خروجی TestScript فیلدهای default دارد — بی‌ضرر).
- فرانت `/plans`: checkbox + فیلد روز، الگوی فرم Docs/38 (`cLabel`+`cFormControl`).

### فاز ۷ — مستندات + تست‌ها
- Docs/18 §4 (ردیف ماتریس)، AGENTS.md (ردیف conventions «Offer a first-auth plan» + Known gaps)، `IDEAS.md` ایده ۷ → «✅ (Docs/39)».
- تست‌ها: unit/mock — گاردها/فرمول/نام/limits/refusal/badge (moq `tik4_net_moq` با داده‌ی `UserProfileModel` — الگوی `AccountMonitoringServiceTest.cs:31`)؛ VM — فاز ۰ + end-to-end تصحیح با FakeNas + `SyncUserActiveInactiveRemoveTest` با fa؛ DB scenario — overview/pending-query با username های یکتا (کنار `ReceiptReviewRepositoryTest`؛ TINYINT→`byte`)؛ فرانت — badge/editor specs.

## اعتبارسنجی

```bash
dotnet build Backend/Photon-Bypass.sln
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite!=Vm'
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite=Vm'
cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless
```

## ریسک‌ها / احتمالات

- **Probe-gated**: اگر Accounting-Start پروفایل fa را فعال نکرد یا `end-time` از API خوانده نشد → fallback: منبع فعال‌سازی = اولین `SessionModel.Started` (فیلتر user، بدون تاریخ) و `end_time = started + days` سمت پنل؛ یا در بدترین حالت گزینه B (فعال‌سازی پنل-محور) — انتخاب در همان جلسه‌ی probe.
- تفاوت 7.20.6/7.21.4 → فاز ۰ روی هر دو.
- binding `DateTime?` برای `end-time` (فاز ۰، مورد ۳).
- timezone روتر/پنل — همان قرارداد موجود (`GetTrafficData` همین‌طور `DateTime.Parse` می‌کند) — بدون تغییر، ثبت در سند.
- snapshot فقط برای فاکتورهای دارای `PlanId`؛ legacy بدون fa.

## خارج از دامنه

- پشتیبانی x-ui (منفی expiryTime) — عمداً رد (D9).
- ایمیل/پیام «فعال شد» پس از تصحیح (اختیاری، بعداً).
- ستون وضعیت فعال‌سازی در گزارش تمدید ادمین (اختیاری، بعداً).
