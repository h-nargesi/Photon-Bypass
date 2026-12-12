# Docs/11-business-flows.md — End-to-end scenarios

> **English summary**: Step-by-step walkthroughs of the common user journeys and the periodic background behaviors: Register, Login, Dashboard/traffic, Renewal (with invoice), traffic sync, capacity management, deactivation cascade, and multi-account delegation. Each has a short Mermaid sequence diagram and the key code anchors.

## 1. Register (ثبت‌نام)

`AuthApplication.Register` → اعتبارسنجی (regex در `AccountBusiness`) → ساخت `PanelUserEntity` (`CreateFromModel`) → هش پسورد لاگین → ذخیره در local DB → هشدار اجتماعی. **هیچ یوزرنیم/رمز VPNای ساخته نمی‌شود** — اکانت VPN اول با اولین خرید می‌آید (Docs/22 D9؛ اکشن فاکتور `n|...` → `PlanApplication.PurchaseNewAccount`).

```mermaid
sequenceDiagram
    participant U as کاربر
    participant CTL as AuthController
    participant APP as AuthApplication
    participant ACC as AccountApplication/Repo
    participant SOC as SocialMediaService
    U->>CTL: POST /api/auth/register (RegisterModel)
    CTL->>APP: Register(model)
    APP->>APP: AccountBusiness.CreateFromModel (username/email/mobile regex)
    APP->>APP: hash password + random VpnPassword
    APP->>ACC: save AccountEntity
    APP->>SOC: NewUserRegistrationAlert (stub / SOCIAL)
    APP-->>U: success
```

> در طراحی اولیه قرار بود کاربر هم‌زمان در ردیوس ثبت شود (`analyse.md:325`)؛ وضعیت فعلی را در کد بررسی کنید (`Docs/12`).

## 2. Login (ورود)

`AuthController.Login` → `AuthApplication.CheckUserPassword` (local DB) → ساخت `TargetArea` (مدیر همه‌ی زیرمجموعه‌ها را می‌بیند) → صدور JWT → `AccessService.LoginEvent` (set cache `TargetArea|{username}`).

پاسخ لاگین (و `GET /api/account/get-user` / `GET /api/vpn/accounts`) لیست اکانت‌های VPN را با `realmName` + `realmTitle` حمل می‌کند؛ سوییچر اکانت در هدر فقط **`realmTitle`** (متن نمایشی سرور) را نشان می‌دهد — `realmName` شناسه‌ی سیستمی است و به مشتری نمایش داده نمی‌شود (Docs/24 D6).

```mermaid
sequenceDiagram
    participant U
    participant CTL as AuthController
    participant APP as AuthApplication
    participant ACC as AccountRepo
    participant ACCS as AccessService (IMemoryCache)
    U->>CTL: POST /api/auth/token (TokenRequest)
    CTL->>APP: CheckUserPassword(user, pass)
    APP->>ACC: load account + verify hash
    alt پسورد اشتباه
        APP-->>U: ApiResult 401 + پیام خنثی یکسان (در صورت فعال بودن SOCIAL: InvalidPasswordAlert)
    else موفق
        APP-->>CTL: TargetModel + TargetArea
        CTL->>ACCS: LoginEvent(user, area keys)  %% cache
        CTL->>CTL: GenerateToken (HmacSha512, expires 1h)
        CTL-->>U: access_token / expires_in=3600
    end
```

## 3. Dashboard / traffic (داشبورد و مصرف)

- `UpdateTrafficData` (در `JobInterval`) به‌صورت دوره‌ای ترافیک را از radius pull می‌کند و در `TrafficData` ذخیره می‌کند.
- صفحه‌ی داشبورد `GET /api/plan/plan-state` را می‌زند که از view `TotalPlanState` وضعیت جاری را می‌خواند (`Docs/09`).
- **به‌روزرسانی لحظه‌ای (Docs/43)**: دکمه‌ی «به‌روزرسانی مصرف» در کارت پلن `POST /api/plan/refresh-plan-state` را می‌زند؛ مصرف همان اکانت از data-plane خوانده و نوشته می‌شود (همان هسته‌ی نویسنده‌ی کارگر، پشت همان توکن per-realm) و پاسخ، وضعیت تازه‌ی پلن است. فقط برای data-planeای که توانایی را اعلام کرده باشد (امروز: x-ui) — روی بقیه دکمه نمایش داده نمی‌شود.
- نمودار ۳۱ روزه از `GET /api/vpn/traffic-data` سرو می‌شود. پنجرهٔ ۳۱ روزه تضمین می‌کند حداقل یک روزِ یکم در پنجره باشد (طول ماه شمسی ۲۹..۳۱ روز)؛ روی محور، روزِ یکمِ هر ماه به‌جای عدد یک با نام ماه برج («آذر») نشان داده می‌شود و تولتیپ هر نقطه تاریخ کاملِ بدون سال («07 آذر») می‌دهد — `tooltipLabels` موازی با `labels` از همان اندیس‌ها.

```mermaid
sequenceDiagram
    participant Job as JobInterval (60m)
    participant MNG as ServerManagementService
    participant RAD as Radius rad-db/rad-api
    participant TD as TrafficDataRepository
    Job->>MNG: UpdateTrafficData
    MNG->>RAD: pull traffic per account
    MNG->>TD: merge TrafficDataEntity
    Note over TD: TotalPlanState view استفاده از این رکوردها
```

## 4. Renewal (تمدید — با فاکتور)

جریان کلیدی `PlanApplication.Renewal`:

1. برآورد قیمت با `PriceCalculator` (Roslyn، کد در DB).
2. بررسی موجودی با `WalletBusiness.CheckMoneyNeed`.
3. **اگر موجودی کافی است**: تراکنش local + `SyncUserAndActive` روی radius + commit (در صورت خطا، `DeactivateUsers` + rollback).
4. **اگر موجودی ناکافی است**: صدور فاکتور با `BillingApplication.GenerateInvoiceCode` و `Action = "{target}t|{count}u|{days}d|{gigabytes}g"`؛ کاربر به درگاه می‌رود.
5. در کال‌بک (`PaymentCallback`)، فاکتور completed می‌شود و `PlanApp.Renewal(accountId, walletId, action)` دوباره اجرا می‌شود؛ این بار موجودی کافی است و تمدید انجام می‌شود.
6. اگر تعداد کاربر کاهش یافته باشد، کانکشن‌های اضافه بسته می‌شوند.
7. **همگام‌سازی مصرف قبل از انباشت (Docs/43 D1/D8)**: در تسویه (`RenewalCore`) درست قبل از خواندن باقیمانده‌ی پلن جاری، مصرف اکانت از data-plane به‌صورت لحظه‌ای همگام می‌شود (`ISessionRadiusSyncService.RefreshAccountTraffic`) تا ورودیِ `StackRemainingTraffic` واقعی باشد. realm مشغول یا خطای خواندن ⇒ تسویه قبل از هر نوشته‌ای متوقف می‌شود (فاکتور معلق می‌ماند)؛ data-plane بدون توانایی ⇒ ادامه روی داده‌ی دوره‌ای. جفت «پوش سهمیه‌ی انباشته + ریست شمارنده» در `SyncUserAndActive` دست‌نخورده است.

در خرید اول و تمدید اکانتِ stale، منوی انتخاب سرور از `GET /api/plan/realms` پر می‌شود و گزینه‌ها **فقط `Title`** را نشان می‌دهد (نه `Name` سیستم‌ی — Docs/24 D6).

```mermaid
sequenceDiagram
    participant U
    participant CTL as PlanController
    participant APP as PlanApplication
    participant BILL as BillingApplication
    participant WAL as WalletRepo
    participant DEL as OnRenewalDelegation
    participant RAD as AccountRadiusSyncService
    U->>CTL: POST /api/plan/renewal (RenewalRequest)
    CTL->>APP: Renewal(target,count,days,gigs)
    APP->>APP: PlanPurchase.Quote → IPriceCalculator.CalculatePackage
    APP->>WAL: GetBalance
    alt موجودی ناکافی
        APP->>BILL: GenerateInvoiceCode(action=t|u|d|g)
        APP-->>U: InvoiceCode -> درگاه
        Note over U: پرداخت
        U->>CTL: GET /api/billing/payment-callback?code
        CTL->>BILL: PaymentCallback(code)
        BILL->>WAL: mark Completed
        BILL->>APP: Renewal(accountId, walletId, action)
        APP->>APP: parse action (t/u/d/g)
    end
    APP->>WAL: BeginTransactionAsync
    APP->>WAL: Save Debit + Renewal
    APP->>DEL: OnRenewalDelegation (انتخاب realm/سرور)
    APP->>RAD: SyncUserAndActive(account, renewal)
    opt تعداد کاربر کمتر
        APP->>RAD: close extra connections
    end
    APP->>WAL: CommitAsync
    APP-->>U: RenewalResult
```

## 5. Traffic sync (همگام‌سازی دوره‌ای ترافیک)

در `JobInterval` (هر ۶۰ دقیقه) به‌عنوان اولین کار سریال: `ServerManagementService.UpdateTrafficData` از radius pull می‌کند، `TrafficDataEntity` را merge می‌کند و `Realm.LastTrafficSync` را به‌روزرسانی می‌کند.

## 6. Capacity management (مدیریت ظرفیت)

`ServerManagementService.CheckUserServerBalance`:
- نرخ مصرف realm را از ترافیک ۳۰ روز گذشته نسبت به ظرفیت مؤثر (جمع `Server.CapacityBytes` سرورهای فعال، یا `Realm.CapacityOverrideBytes` — واحد هر دو **بایت**؛ Docs/24 D1) محاسبه می‌کند.
- اگر <۱۰٪ یا >۹۰٪ باشد هشدار ادمین (`SocialMediaService.AlarmServerCapacity`).
- هنگام تمدید جدید، realm کم‌بار برای `RestrictedRealmId` انتخاب می‌شود (`PlanRepo.GetTopRestrictedRealmId`).

```mermaid
flowchart LR
    TD[TrafficData 30d] --> CALC[Realm rate vs capacity]
    CALC -->|<10% or >90%| ALARM[AlarmServerCapacity]
    CALC --> PICK[Pick low-load realm]
    RENEW[New Renewal] --> PICK --> RESTRICT[RestrictedRealmId]
```

## 7. Deactivation cascade (آبشار غیرفعال‌سازی)

در `JobInterval` (موازی با Task.WaitAll):
- **`InactiveAbandonedUsers`** (`AccountMonitoringService`): اکانت‌های رهاشده پس از `MaxDaysDeactivatePlanToDisable=7` روز غیرفعال می‌شوند و پس از `MaxDaysDeactivatePlanToDelete=40` روز از radius حذف می‌شوند (آبشار ۴۰روزه اکانت را `Deactivated` می‌کند — `SetDeactivated`).
- **`DeactivateInvalidRadiusUsers`** (`AccountRadiusSyncService`): فقط اکانت‌های خودِ پنل — نام‌هایی که ردیف `PlanState` دارند (`Suspended`/`Deactivated`/`Blocked`، یا `Active` متعلق به realm دیگر = کپی قدیمی) — روی هر سرور با `SweepDeactivateUsers` غیرفعال می‌شوند (مالکیت = وجود در `PlanState`، Docs/17 D17)؛ هر نام بیرون از `PlanState` (کلاینت دستی/`probe`ی اپراتور) هرگز لمس نمی‌شود و فقط وقتی چیزی واقعاً خاموش شد یک خط لاگ نوشته می‌شود. این sweep تضمین می‌کند تعلیق/غیرفعال‌سازی مدیریتی حتی اگر sync فوری شکست خورده باشد حداکثر ظرف یک ساعت روی همه‌ی سرورها اعمال شود — و شکست سنکرونِ فوریِ آبشار بدهی (§9) را هم جبران می‌کند؛ هرگز چیزی را دوباره فعال نمی‌کند.
- **`NotifSendServices`** (`AccountMonitoringService`): هشدار پایان پلن به‌صورت ایمیل/واتساپ با throttle `DelayBetweenWarnings=20h` — لیست ورودی از قبل `Status is not (Deactivated or Blocked)` فیلتر می‌شود.
- بلوک چهار شاخه‌ی موازی داخل try/catch است: شکست هر شاخه فقط `Log.Error` می‌دهد و بقیه‌ی شاخه‌ها (که `Task.WhenAll` منتظرشان مانده) اجرا شده‌اند؛ **قاعده‌ی آستانه‌ی کیف پول (`WalletThresholdService.CheckAndApply`) بعد از بلوک موازی همیشه اجرا می‌شود** (Docs/15 تصمیم ۶، O1).

```mermaid
flowchart TB
    PS[All PlanState] --> A{InactiveAbandonedUsers}
    PS --> B{DeactivateInvalidRadiusUsers}
    MON[monitored list: Status not in 2, 3] --> A
    MON --> C{NotifSendServices}
    A -->|>7 day inactive| DA[Deactivate in Radius]
    A -->|>40 day inactive| RM[Remove from Radius + SetDeactivated]
    B -->|no valid plan or Status != 0| DA
    C -->|IsFinishing &amp; !OverWarningTime| EM[Email + WhatsApp SOCIAL]
    C -->|update LastWarningTime| TH[throttle 20h]
```

## 7b. Two-stage deactivation (غیرفعال‌سازی دووضعیتی — Docs/20 D13)

`POST /api/user/set-status` وضعیت سه‌مقداری `AccountStatus` را تنظیم می‌کند (جایگزین `set-active`):

| وضعیت | لاگین پنل | VPN | تمدید |
|---|---|---|---|
| `Active=0` | ✅ | فعال (در valid-set ساعتی) | ✅ |
| `VpnSuspended=1` | ✅ | غیرفعال در همه‌ی سرورها | ❌ `UserException` با پیام «سرویس VPN شما توسط مدیریت غیرفعال است…» |
| `Deactivated=2` | ❌ (401 از `CheckUserPassword`/`RebuildTargetArea`) | غیرفعال | ❌ (از `GetActiveUser` رد می‌شود) |

- ترنزیشن آزاد بین هر سه وضعیت (شامل 2→1: بازگرداندن لاگین بدون فعال‌سازی VPN)؛ same-status → موفق بدون عارضه جانبی.
- **آبشار روی اکانت‌های VPN (Docs/15 فاز بررسی)**: غیرفعال‌سازی پنل فقط اکانت‌های `Active` را `Deactivated` می‌کند و فعال‌سازی فقط `Deactivated → Active` (CAS `SetStatusFrom`)؛ اکانت‌های `Suspended` (مدیر) و `Blocked` (بدهی) در هر دو جهت دست‌نخورده می‌مانند و اکانتی که خریدِ ردشده دارد در فعال‌سازی رد می‌شود (تا تسویه بدهی).
- بعد از ذخیره، sync فوری best-effort (`ActivateUsers`/`DeactivateUsers`) فقط روی اکانت‌های تغییرکرده داخل try/catch اجرا می‌شود — شکست فقط `Log.Error` می‌دهد و sweep ساعتی آشتی می‌کند؛ بستن اتصال‌های زنده کار خود سرور مدیریت کاربر است (D-D).
- ترنزیشن‌های درگیر `Deactivated` کش `TargetArea|{username}` را بی‌اعتبر می‌کنند.
- قاعده‌ی نگاشت در کد: «portal-accessible» = `Status in (0,1)` (لاگین/دسترسی/بازیابی رمز) و «VPN-valid» = `Status = 0` (کانفیگ فعال، برآورد ظرفیت، قاعده‌ی آستانه‌ی کیف پول).
- قاعده‌ی کیف پول (`WalletThresholdService`): فقط اکانت‌های `Active` را لمس می‌کند — بازیابی موجودی هرگز VPNِ تعلیق‌شده توسط مدیر یا مسدودِ بدهی را روشن نمی‌کند. دو مسیر دارد: تور ساعتی `CheckAndApply` (فقط گذارها) و ارزیابی رویدادیِ `Evaluate(payer)` بعد از هر رخداد مالی — داخل `IAccountSettlementGate`، همیشه اعمال، History فقط در گذار، فرمان Radius با retry و best-effort (Docs/15 تصمیم ۶؛ Docs/04).

## 9. Receipt review + debt cascade (بررسی رسید و آبشار بدهی — Docs/15 فاز بررسی)

ادمین در `/receipts` صف رسیدهای بررسی‌نشده را می‌بیند (تصویر یا متن + موجودی پرداخت‌کننده) و تایید یا رد می‌کند؛ هر دو زیر `IAccountSettlementGate` روی پرداخت‌کننده سریال و در تراکنش‌اند، سنکرون Radius و History بعد از commit:

```mermaid
flowchart TB
    R[Admin rejects receipt] --> T1[Invoice Verifying → Failed<br/>credit row Verifying → Failed]
    T1 --> S{strict balance<br/>Completed + Rejected < T?}
    S -->|no| C1[commit]
    S -->|yes: shortfall A| RV[reject newest Completed purchases<br/>until Σ ≥ A — whole, never the Renewal row]
    RV --> BL[their Active accounts → Blocked]
    BL --> C1
    C1 --> RS[radius DeactivateUsers — best-effort, hourly sweep reconciles]
    C1 --> H1[History: payer «رسید رد شد.» + «N خرید … باطل شد.»<br/>one blocked row per account owner]
    C1 --> N[social-first notice, email fallback]
    A2[Admin approves receipt<br/>or Wallet adjust Credit] --> T2[credit → Completed]
    T2 --> RST[restore rejected purchases oldest-first<br/>newest ones covering A' stay rejected]
    RST --> UB[account → Active once none of its purchases is rejected]
    UB --> C2[commit → radius ActivateUsers + History]
```

- رد خرید پول برنمی‌گرداند (ردیف دبیت `Rejected` می‌شود و می‌شمارد)؛ با اولین رد، رسیدهای `Verifying` دیگرِ همان پرداخت‌کننده هم از موجودی خارج می‌شوند (note 4).
- اکانت `Blocked`: تمدید/خرید/دانلود کانفیگ با «ابتدا بدهی را تسویه کنید!» رد می‌شود؛ toggle دستی آن را عوض نمی‌کند؛ فقط پول واقعی (تایید رسید یا اعتبار ادمین) بازش می‌کند.
- بن خرید (D11): با موجودی شمرده‌شده زیر آستانه، `Renewal`/`NewAccount` اصلاً فاکتور صادر نمی‌کنند؛ شارژ آزاد است.

## 8. Multi-account delegation (تکلیف زیرمجموعه)

کاربر مدیر با `target` زیرمجموعه‌ی خود عمل می‌کند:

```mermaid
sequenceDiagram
    participant M as Manager (frontend)
    participant CTL as Controller
    participant ACCS as AccessService
    participant JC as JobContext
    participant APP as Application
    M->>CTL: request ?target=subuser
    CTL->>ACCS: LoadJobContext(subuser) -> CheckAccess(manager, subuser)
    alt دسترسی مجاز
        ACCS->>JC: set Target=subuser
        CTL->>APP: use JobContext.Target
        APP-->>M: result for subuser
    else غیرمجاز
        ACCS->>CTL: UserException(403)
        CTL-->>M: 403 ApiResult
    end
```

> نکته: اکانت با `Id==1` (admin) در سطح دسترسی به همه‌ی کاربران دسترسی دارد (تعریف `TargetArea` در لاگین).
