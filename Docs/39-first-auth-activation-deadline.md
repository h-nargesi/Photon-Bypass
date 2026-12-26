# 39 — first-auth (شروع با اولین اتصال) + مهلت فعال‌سازی: تصمیمات

> **English summary**: Decision record for idea 7 — Mikrotik User Manager renewals whose
> time window starts at the user's **first successful authentication** (`starts-when=first-auth`).
> The activation-**deadline** interpretation was chosen over an unbounded window: the settlement
> writes the deadline as the renewal's initial `ExpirationDate` (D1), RouterOS enforces the real
> window, and the hourly job corrects the date once (D7 — a second writer to the D16 column;
> D13 — the matching renewal assignment's `end-time`, else the earliest persisted
> post-purchase `TrafficData.StartSession`, never `PlanState.LastConnectTime`). A never-activated account rides the existing
> abandonment lifecycle with **no new enforcement code** (D6). The flag lives on the plan
> (`PricingPlan.StartsOnFirstAuth` + `ActivationDeadlineDays`) and travels the established
> quote-snapshot pipeline; the UM profile name gets an `-fa` suffix (D4); x-ui refuses the flag
> at issue time and in the adapter (D9); a renewal/estimate on a pending activation is refused
> (D5). Probes on the test VM (phase 0) pin the RouterOS facts the design stands on.

منبع: `IDEAS.md` ایده ۷. سند اجرا: plan `.kilo/plans/1796490918848-first-auth-activation-deadline.md`.

## ۱. زمینه

- `ProfileModel.StartsWhen` از قبل `FirstAuth` را مدل می‌کند ولی `UserManagerHelper.GetProfile`
  همیشه `Assigned` می‌نویسد.
- `Renewal.ExpirationDate` یک‌بار در تسویه فریز می‌شود (Docs/17 D16) و NULL یعنی نامحدود —
  با first-auth، تاریخ واقعی تا اولین auth معلوم نیست.
- ایده‌ی اولیه‌ی مالک (انقضای «تخمینی» + تصحیح) در جلسه‌ی 2026-12-05 به **مهلت فعال‌سازی**
  بازچارچوب شد: مقدار اولیهْ deadline واقعی است، نه حدس — «اگر تا X وصل نشوی، پلن باطل می‌شود».

## ۲. تصمیم‌ها

### D1 — مقدار اولیه = مهلت فعال‌سازی ✅

در تسویه: `ExpirationDate = LaterOf(now, current_expiry) + ActivationDeadlineDays`
(تمدید: مهلت از پایان پلن جاری؛ خرید اول: از الان). بعد از اولین auth یک‌بار تصحیح:
`ExpirationDate = end_time`، `ActivationDate = end_time − TimeLimitInDays`.

### D2 — تعریف روی پلن ✅

`PricingPlan.StartsOnFirstAuth BIT NOT NULL DEFAULT 0` + `ActivationDeadlineDays SMALLINT NULL`؛
`CK_PricingPlan_FirstAuth`: `StartsOnFirstAuth = 0 OR (ActivationDeadlineDays BETWEEN 1 AND 365)`.
فرم ادمین قبل از CHECK پیام دوستانه می‌دهد (الگوی Docs/33). first-auth ویژگی قرارداد
محصول است، نه محور انتخاب مشتری و نه خروجی محاسبه‌گر — سابقه‌ی burst-only-in-calculator
(Docs/37 D2) اینجا تعمیم نمی‌یابد: burst خروجی شکل‌دهی سهمیه است، این بولینِ چرخه‌ی عمر
به‌علاوه‌ی پارامتر عملیاتی ادمین است.

### D3 — مسیر پرچم ✅

plan → `PlanQuote` (مهر هاست، **غیر `required`** — قرارداد اسکریپت‌های Roslyn موجود
نمی‌شکند؛ مثل `PlanId`) → snapshot فاکتور `Invoice.QuoteStartsOnFirstAuth`/
`QuoteActivationDeadlineDays` (Docs/29: تسویه دوباره محاسبه نمی‌کند) → `PurchaseLimits`
→ `Renewal.FirstAuth + ActivationDate`. `PurchaseAction` فقط مسیریابی می‌ماند.

### D4 — نام پروفایل ✅

دوقلوی `-fa` روی طرح Docs/37 D3: `profile[-tr{gigabytes}G][-ex{days}d][-sp[{burst}M]{rate}M]-fa` با
`StartsWhen = FirstAuth`؛ دوقلوی assigned همان محورها با پسوند `-as` است. همان `Validity` و
limitation-assignment های name-keyed؛ ساخت زیر قفل `user-manager-config:{radius.Id}` (Docs/37 D5).
`NameForUsers` پسوند `", starts on first use"` می‌گیرد تا اپراتور دوقلوها را اشتباه نگیرد.

### D5 — تمدید/تخمین روی pending رد می‌شود ✅

> **Amended by [Docs/50](50-sequential-renewal.md) D8 (implemented 2026-12-23 … 2026-12-26):** the refusal is lifted; a purchase on a pending activation is queued behind it. A queued first-auth grant waits at the head for its first session, its deadline counted from the actual end of the previous grant; an elapsed deadline expires the grant and starts the next one. D4's profile name gains the `-u{n}` segment of Docs/50 D6. Since 2026-12-26 a first-auth grant is assigned to the router ahead of time once every grant in front of it is applied (the Docs/50 D8 push rule), and an activated first-auth grant's window starts at its `ActivationDate`.

اگر آخرین renewal اکانت fa و `ActivationDate IS NULL` باشد: «پلن شما هنوز شروع نشده؛
ابتدا اتصال برقرار کنید» — در issue (`Renewal`/`Estimate`) و دفاعی در `RenewalCore`.
دلیل: رفتار RouterOS با دو پروفایل waiting برای یک کاربر نامعلوم است و نیازی واقعی به
انباشت روی پلنِ شروع‌نشده نیست. این رد تضمین می‌کند تنها renewal آخرِ هر اکانت می‌تواند
pending باشد.

### D6 — اجرای مهلت توسط sweep موجود ✅ (بدون کد اجرایی جدید)

`InactiveAbandonedUsers` شرط `expiration <= now` را می‌گیرد؛ ساعت بی‌فعالیتی برای اکانت
هرگز-وصل‌نشده به `VpnAccount.Created` برمی‌گردد (7 روز → غیرفعال روی روتر؛ 40 روز از
Created → `Deactivated` + `RemoveUsers`). ثبت رفتار مؤثر:
- مهلت ≥ ۴۰ روز → حذف مستقیم در اولین sweep بعد از مهلت؛ مهلت ۳۰ روزه → غیرفعال ~روز ۳۰،
  حذف روز ۴۰ (= «مهلت + ۱۰ روز»).
- **مرز نرم ~۱ ساعته**: auth بعد از مهلت ولی قبل از اجرای job ساعتی → RouterOS پنجره‌ی
  کامل می‌دهد، `end-time` می‌نشیند، تصحیح بالا می‌رود و sweep فایر نمی‌شود.
- احیای Docs/31 شیر اطمینان می‌ماند (تمدیدِ اکانت Deactivated دوباره provisioning می‌کند).
- پیام کهنه‌ی «دو ماه» در `AccountMonitoringService` با ثابت ۷ روز ناسازگار بود — در همین
  تغییر رفع شد.

### D7 — تصحیح idempotent؛ نویسنده‌ی دوم ✅ (اصلاح Docs/17 D16)

نویسنده‌ی اول `PlanApplication` (مهلت)، نویسنده‌ی دوم job ساعتی `FirstAuthActivationSync`؛
فقط وقتی `ActivationDate IS NULL`؛ تراکنش per-batch. **دو منبع به ترتیب اعتبار:**
1. `end-time` ردیف دقیق `user-manager/user-profile` روتر (Docs/39 D13) —
   `ActivationDate = end_time − TimeLimitInDays`، `ExpirationDate = end_time`.
2. **Fallback داده‌ی ترافیک**: کمینه‌ی `TrafficData.StartSession` برای همان اکانت با
   `StartSession >= Renewal.Created` → `ActivationDate = StartSession`،
   `ExpirationDate = ActivationDate + TimeLimitInDays`.

`PlanState.LastConnectTime` منبع فعال‌سازی نیست: بیشینه‌ی sessionهای دارای ترافیک مثبت
است و reconnect می‌تواند انقضا را جابه‌جا کند یا session صفر-ترافیک را از دید بیندازد.
زمان اجرای poll نیز استفاده نمی‌شود؛ session شروع‌شده حتی با ترافیک صفر در
`TrafficData` ذخیره می‌شود. هیچ session واجدشرطی یعنی renewal همچنان pending و مهلت اولیه
بدون تغییر می‌ماند. یک `ExpirationDate` گذشته اگر از اولین session معتبر به‌دست آمده باشد
می‌تواند صحیح باشد؛ timestamp روتر فقط وقتی پذیرفته می‌شود که فعال‌سازی مستنتج از آن
قبل از زمان ایجاد renewal نباشد.

### D8 — گیت‌های نمایش/هشدار هنگام pending ✅

Predicate `ActivationPending` (has_plan && FirstAuth && ActivationDate IS NULL)؛
`IsExhausted` پارامتر pending می‌گیرد (display-only؛ sweep شرط inline خودش را دارد و
بدون گیت می‌ماند — مهلت باید فایر شود)؛ `NotifSendServices` pending را skip می‌کند.
Badge: حالت ششمِ derived «شروع نشده» بر «اتمام پلن» مقدم است تا وقتی status = Active.
`RemainsTitle` هنگام pending = «شروع با اولین اتصال» + تاریخ مهلت.

### D9 — x-ui رد می‌کند ✅ (الزام صریح ایده)

(الف) `Plans()` پلن‌های fa را برای realm با دیتاپلین xui از لیست حذف می‌کند؛ (ب) گارد
post-quote در PlanApplication قبل از `IssuePlanInvoice` (`GetDataPlaneInfo(realm).Kind ==
Xui` → `UserException`؛ quote محاسبه‌ی خالص است)؛ (ج) throw دفاعی در
`AccountRadiusSyncXuiService.SyncUserAndActive`. مقدار منفی `expiryTime` (که x-ui می‌فهمد)
عمداً استفاده نمی‌شود — تصمیم مالک.

### D10 — probe قبل از schema ✅ — اجرا شد (۲۰۲۶-۱۲-۰۵، VM تست Mikrotik-Base، RouterOS **7.20.6 stable**)

`FirstAuthProfileProbeTest` (VM tier، `PROBE-FA`، مسیر production یعنی
`SyncUserAndActive` با renewal واقعی fa + FakeNas). فکت‌های pin شده:
- **assignment**: ردیف fa واقعاً `state=waiting` و `end-time=not-yet-running` است —
  فرض D1 برقرار؛ مهلتِ نوشته‌شده در پنل تنها تاریخ موجود است.
- **binding**: مقدار `not-yet-running` رشته است، نه تاریخ — `UserProfileModel.EndTime`
  به `string?` تغییر کرد و همه‌ی مصرف‌کننده‌ها از طریق `EndTimeAsDate()` پارس می‌کنند
  (binding مستقیم `DateTime?` روی ردیف waiting می‌شکند).
- **auth**: پروفایل waiting بااین‌حال Access-Accept می‌دهد (code=2) و نشست ساخته
  می‌شود — کاربر قبل از شروع پنجره می‌تواند وصل شود؛ نشست همان سیگنال فعال‌سازی
  پنل-محور است.
- **فعال‌سازی هرگز رخ نمی‌دهد (7.20.6)**: بعد از auth، Accounting-Start، Interim و
  Stop (چرخه‌ی کامل نشست)، ردیف fa همچنان `waiting/not-yet-running` ماند → منبع ۱ِ
  D7 بی‌پاسخ است و fallback پنل-محور (منبع ۲) عملاً منبعِ کار روی این نسخه است.
  اگر روزی probe روی RouterOS جدیدتر سبزِ «فعال شد» بدهد، منبع ۱ دوباره primary
  می‌شود (پین probe همین را می‌گوید).
- **نام‌گذاری production**: همان روز `profile-26843545600B-10d-fa` با `starts-when=first-auth`
  روی روتر ساخته شد (D4 روی مسیر واقعی تأیید شد). طرح نام از ۲۰۲۶-۱۲-۰۸
  `profile-tr25G-ex10d-fa` است (Docs/37 D3).
- **حالت mixed** (ثبت اولین اجرا): وقتی پروفایل assigned دیگریِ همان کاربر در حال
  اجراست، ردیف fa از طریق auth/accounting فعال نمی‌شود — پروفایل running به درخواست
  جواب می‌دهد؛ حالت خالص (فقط fa) همین نتیجه را دارد روی این نسخه.
- فیلتر API بر اساس `user` + `profile` کار می‌کند (بدون فیلتر تاریخ — Docs/27 F5).

### D11 — گارد قرارداد ✅

quote با `StartsOnFirstAuth && Days == null` → `UserException` (fa بدون پنجره‌ی زمانی
متناقض است)؛ دفاعی مشابه در تسویه.

### D12 — عنوان پلن ✅

`GetPlanTitle` (روی `IRenewalEntity`) پسوند «(شروع با اولین اتصال)» — فاکتور/History/
توضیح debit کیف پول خوانا می‌شود.

### D13 — هویت assignment و مبدأ دقیق fallback ✅ (۲۰۲۶-۱۲-۱۴)

در ساخت انتساب `user-profile` هیچ `comment` ارسال نمی‌شود؛ `VM04` این پارامتر را نمی‌پذیرد.
برچسب‌های قبلی `photon-renewal:{Renewal.Id}` همچنان برای تشخیص تمدید خوانده می‌شوند. ردیف‌های بدون comment
فقط وقتی پذیرفته می‌شوند که برای username/profile دقیقاً یک ردیف candidate وجود داشته
باشد. انتخاب «اولین end-time قابل‌خواندن» از میان چند ردیف هم‌نام ممنوع است.

اگر روتر هنوز `not-yet-running` برگرداند یا ردیف دقیق/تاریخ قابل‌اتکا نداشته باشد،
fallback از یک aggregate روی `TrafficData`، کمینه‌ی `StartSession` پس از `Renewal.Created`
را برای renewalهای pending می‌گیرد. بنابراین reconnect و sessionهای پیش از خرید نمی‌توانند
تاریخ شروع را جلو/عقب ببرند؛ session با ترافیک صفر هم قابل‌استفاده است. اگر تاریخ انقضای
روتر، پس از کسر مدت پلن، فعال‌سازی‌ای پیش از زمان خرید نتیجه دهد، آن پاسخ کنار گذاشته و
fallback بررسی می‌شود؛ تاریخ انقضای گذشته به‌خودی‌خود رد نمی‌شود. تست‌ها انتخاب بین دو
ردیف روتر هم‌نام، اولین session صفر-ترافیک، reconnect دیرتر، session قبل از خرید، و انقضای
گذشته اما معتبر را پوشش می‌دهند.

> **Sibling probe — [Docs/50](50-sequential-renewal.md) D8 (2026-12-24).** `UserManagerQueueProbeTest` on the same VM answers what this section left open for ordinary profiles: two ordinary profiles assigned to one user through the production path are both `running` at assignment, each ending at assignment + its own validity, and the session lifecycle moves neither row — User Manager does not run assigned profiles one after another, so the sequential push carries the head only. With at most one assignment per user the grant-to-row identity question of D13 loses its sting. The same probe pins that the user-level `shared-users` answers the latest purchase (Docs/50 D6).

## ۳. زنجیره‌ی ستون‌ها

```
PricingPlan(StartsOnFirstAuth, ActivationDeadlineDays)
  → PricingPlanChoice/PlanChoiceModel (برچسب کارت خرید)
  → PlanQuote(StartsOnFirstAuth, ActivationDeadlineDays) [host-stamped]
  → Invoice(QuoteStartsOnFirstAuth, QuoteActivationDeadlineDays)
  → PurchaseLimits → Renewal(FirstAuth, ActivationDate)
  → TotalPlanState → PlanState → GetAccountsOverview → UserAccountOverviewModel
  → UserVpnAccountModel(ActivationPending) → account-status.ts («شروع نشده»)
```

## ۴. بازخوانی ساعتی

> **English (amended 2026-12-26, Docs/50 D8):** the candidate is the pending first-auth **head** of an active account — `FirstAuth = 1`, `ActivationDate IS NULL`, and `State = Active` or the legacy NULL row — never a `Queued` row and never simply the account's latest renewal. The adapter looks the `-u{n}` profile name up and falls back to the pre-D6 name. The session fallback counts sessions from `COALESCE(StartAt, Created)`, so the head's earlier sessions never activate a grant that was queued behind it. The correction re-reads the row by its id and stamps it only while it is still pending.

`IRenewalRepository.GetPendingFirstAuth()` (سرِ صفِ first-auth و pending هر اکانت، join
VpnAccount برای Status=Active و RealmId) → گروه per realm → `SessionRadiusSrv` متد جدید →
آداپتور UM با `user`+`profile` ردیف دقیق را می‌خواند؛
ردیف یکتای legacy بدون comment هم پذیرفته می‌شود. اگر `end-time` معتبر به‌دست نیاید،
`GetFirstTrafficSessionStarts` کمینه‌ی `StartSession` ذخیره‌شده پس از رسیدن grant به سرِ صف را
در یک query گروهی می‌خواند. سپس renewal فقط اگر هنوز pending باشد، با شناسه‌ی خودش
در تراکنش با هر دو تاریخ stamp می‌شود. ترتیب در
`JobInterval` بعد از `UpdateTrafficData` است.

## ۵. خارج از دامنه

پشتیبانی x-ui (D9)؛ ایمیل/پیام «فعال شد» پس از تصحیح؛ ستون وضعیت فعال‌سازی در گزارش
تمدید ادمین.

## ۶. لاگ تشخیصیِ sync (۲۰۲۶-۱۲-۱۱ — برای تست عملی TODO «گزینه first-auth روی میکروتیک ست نمی‌شود»)

هر `SyncUserAndActive` ادمیتور User Manager حالا یک خط `Log.Information` می‌نویسد:

```
UserManager profile assignment: radius={server}, user={username}, profile={name}, starts-when={first-auth|assigned}, row={created|existing}
```

نام دقیق ردیف پروفایلی که کاربر به آن بسته می‌شود، مقدارِ خواسته‌شده‌ی `starts-when` و اینکه
ردیفِ همان نام **جدید ساخته شده** یا **موجود پذیرفته شده** — چک‌براساس‌نامِ `CheckProfile`
هرگز `starts-when` ردیف موجود را ترمیم نمی‌کند، پس `row=existing` در اولین خریدِ یک شکل
یعنی ردیف هم‌نامِ ازپیش‌موجود پذیرفته شده و مقدار واقعی‌اش باید در print روتر دید
(فرضیه‌ی H2 در بررسی TODO). مقایسه‌ی سمت روتر:

```
/user-manager/profile print detail without-paging where name~"-fa"
/user-manager/user-profile print detail without-paging where user=<username>
```

(ترتیب `without-paging` قبل از `where` — Docs/25 §7.) تست unit
`AccountRadiusTest.SyncUserAndActive_FirstAuthRenewal_SendsTheFaTwinAndLogsTheProfileRow`
قرارداد wire را هم pin می‌کند: فرمان `/user-manager/profile/add` دوقلوی fa باید
`=starts-when=first-auth` بفرستد و همان نام در خط لاگ ظاهر شود؛ دوقلوی `-as` پارامتر را
نمی‌فرستد (tik4net مقدار default را در add حذف می‌کند — default روتر خودش assigned است).

## ۷. ریشه‌ی TODO «first-auth روی میکروتیک ست نمی‌شود» — snapshot فاکتور (۲۰۲۶-۱۲-۱۱، رفع شد)

لاگ ۲۰۲۶-۱۲-۱۱ ۱۴:۴۴ (`events-20261211.log:581`): خرید پلن fa (پلن ۶، پرچم ساعت ۱۴:۴۲
ذخیره شده) → تسویه → `profile-ex30d-sp8M4M-as, starts-when=assigned, row=created`. ردیف
فاکتور: همه‌ی ستون‌های `Quote*` پر **به‌جز** `QuoteStartsOnFirstAuth/QuoteActivationDeadlineDays`
(NULL). ریشه: **`InvoiceRepository.Insert` و `ReadColumns` لیست‌های دست‌نویس ستون‌اند**
(الگوی Docs/29/D8) و کامیت Docs/39 فقط entity/DB/application را wire کرد — دو ستون fa هرگز
به هیچ‌کدام از دو لیست اضافه نشد. پس پرچم دوبار گم می‌شد: در INSERT نمی‌نشست و حتی اگر
می‌نشست، خواندن تسویه (`ReadQuote` → `GetByCode` → `ReadColumns`) null می‌خواند؛
`PurchaseLimits.From` → `Renewal.FirstAuth=0` → دوقلوی `-as`. تست یکپارچگی fa هم وجود نداشت
(`Invoice_QuoteSnapshot_RoundTrips` برای burst گسترش یافته بود — Docs/37 — نه برای fa).

رفع (همان روز): هر دو لیست در `InvoiceRepository` ستون‌های
`QuoteStartsOnFirstAuth`/`QuoteActivationDeadlineDays` را گرفتند و
`BillingP2Test.Invoice_QuoteSnapshot_RoundTrips` هر دو حالت را pin می‌کند (fa=true/۳۰
برمی‌گردد؛ فاکتور بدون پرچم null می‌ماند → تسویه‌ی پلن عادی دست‌نخورده). فاکتورهای صادرشده
قبل از رفع (مثل 10014) بدون fa تسویه شده‌اند — همان معنای legacy (D3)؛ اکانت ۷۶۸ پلن عادی
۳۰روزه دارد و با یک خرید جدیدِ fa دوباره قابل تست است.
