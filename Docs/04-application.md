# Docs/04-application.md — Application layer & use cases

> **English summary**: The `Application` project hosts use-case services (`Auth`, `Account`, `Plan`, `Billing`, `Connection`, `Vpn`, `Basics`) plus management services (`ServerManagementService`, `AccountMonitoringService`) and the Quartz `JobInterval` (60 min). All registered `AddLazyTransient` in `Application/ServiceFactory.cs:24`. Cross-account context flows through `IJobContext`; long flows use repository transactions; `IPlanApplication.OnRenewal/OnRenewalDelegation` are static hooks for multi-account delegation.

## Application services (سرویس‌های کاربردی)

ثبت در `Backend/Application/ServiceFactory.cs:24` (همگی `AddLazyTransient`):

| Interface | Implementation | Role | Key methods |
|---|---|---|---|
| `IAuthApplication` | `AuthApplication` | احراز هویت | `CheckUserPassword`, `ForgetPassword`, `ResetPassword`, `Register` |
| `IAccountApplication` | `AccountApplication` | مدیریت اکانت | `GetUser`, `GetFullInfo`, `EditUser`, `ChangePassword`, `GetHistory`, `GetActiveUser` |
| `IPlanApplication` | `PlanApplication` | وضعیت/تمدید پلن | `GetPlanState`, `GetPlanInfo`, `Estimate`, `Renewal` (چند overload) |
| `IBillingApplication` | `BillingApplication` | فاکتور و پرداخت | `GenerateInvoiceCode`, `GetInvoice`, `PaymentCallback` |
| `IConnectionApplication` | `ConnectionApplication` | اتصال‌های فعال | `GetCurrentConnectionState`, `CloseConnection` |
| `IVpnApplication` | `VpnApplication` | کانفیگ/گواهی/ترافیک | `ChangeVpnPassword`, `SendCertEmail`, `TrafficData` |
| `IBasicsApplication` | `BasicsApplication` | اطلاعات عمومی | `GetPrices` (بدون لاگین) |
| `IServerManagementService` | `ServerManagementService` | مدیریت پس‌زمینه | `UpdateTrafficData`, `CheckUserServerBalance` |
| `IAccountMonitoringService` | `AccountMonitoringService` | مانیتورینگ اکانت | `NotifSendServices`, `InactiveAbandonedUsers` |
| `IOutboxService` | `OutboxService` (`Application/Outbox`) | outbox تراکنشی کارِ اعمال سرور (Docs/56 D9) | `Enqueue` (داخل تراکنشِ فراخوان), `RunDueAsync`, `Reactivate`, `Close` |

سرویس‌های Radius (`IAccountRadiusSyncService`, `ISessionRadiusSyncService`) در `Infrastructure` پیاده شده‌اند (`Docs/06`) ولی اینترفیسشان در `Domain` است و Application از همان اینترفیس استفاده می‌کند — هرگز پیاده‌سازی خاصی را مستقیم فراخوانی نکنید.

## Background job (کار پس‌زمینه)

`JobInterval` (`Backend/Application/Management/JobInterval.cs:11`) یک IJob کوارتز است که هر **۶۰ دقیقه** اجرا می‌شود (`IntervalInMinutes = 60`؛ trigger در `Application/ServiceFactory.cs:34`). کنارش، **`OutboxWorker`** (`Application/Outbox/OutboxWorker.cs`) هر **۵ ثانیه** (`IntervalSeconds = 5`، شروع ۵ ثانیه بعد از بالا آمدن host) کارِ dueی outbox را claim و اعمال می‌کند (Docs/56 D9) — تلاش اول هر آیتم را خود producer بعد از commit با `IOutboxService.RunDueAsync` می‌فرستد؛ این job فقط تور ایمنی retry/lease است و `IOutboxEffectHandler` فعلاً هندلری ثبت‌شده ندارد (فاز ۳ تسویه‌ی مالی وایر می‌کند؛ kind بدون هندلر terminal می‌شود، نه skip).

```mermaid
flowchart TB
    Start([JobInterval - every 60 min])
    Start --> T1[UpdateTrafficData<br/>ServerManagementService]
    T1 --> Load[Load all PlanState]
    Load --> Par{4 parallel tasks<br/>Task.WhenAll — try/catch}
    Par --> P1[NotifSendServices<br/>AccountMonitoringService #1]
    Par --> P2[DeactivateInvalidRadiusUsers<br/>AccountRadiusSyncService]
    Par --> P3[InactiveAbandonedUsers<br/>AccountMonitoringService #2]
    Par --> P4[CheckUserServerBalance<br/>ServerManagementService]
    Par --> WT[CheckAndApply<br/>WalletThresholdService]
```

> نکته: هر شاخه parallel یک Scope جدید (`CreateScope`) می‌سازد تا سرویس‌های Scoped در یک Job Singleton درست resolve شوند.

> نکته: شکست `UpdateTrafficData` یا هر شاخه‌ی موازی فقط `Log.Error` می‌دهد (`JobInterval.Execute`)؛ `Task.WhenAll` منتظر همه‌ی شاخه‌ها می‌ماند و قاعده‌ی کیف پول بعد از بلوک موازی همیشه اجرا می‌شود (Docs/15 تصمیم ۶، O1).

چهار کار موازی:
1. **`NotifSendServices`** — هشدار پایان پلن (ایمیل/واتساپ) با throttle `DelayBetweenWarnings` (۲۰h).
2. **`DeactivateInvalidRadiusUsers`** — غیرفعال‌سازی کاربران ردیوس که دیگر پلن معتبر ندارند.
3. **`InactiveAbandonedUsers`** — غیرفعال‌سازی اکانت‌های رهاشده (پس از ۷ روز) و حذف از ردیوس (پس از ۴۰ روز).
4. **`CheckUserServerBalance`** — بررسی ظرفیت realmها و هشدار ادمین.

## Wallet threshold rule (قاعده‌ی آستانه‌ی کیف پول — `WalletThresholdService`)

`IWalletThresholdService` (scoped، `Application/Management/WalletThresholdService.cs`) دو ورودی دارد که یک منطق مشترک (`ApplyUser`) را اجرا می‌کنند؛ هر دو فقط اکانت‌های `Active` کاربر را لمس می‌کنند، `VpnAccount.Status` را تغییر نمی‌دهند (مکانیزم جدا: `DebtCascadeService` → `Blocked`) و state را با ردیف History (`Title = «آستانه کیف پول»`، `Value = deactivated|activated`) نگه می‌دارند:

| ورودی | کجا | معنی |
|---|---|---|
| `CheckAndApply()` | انتهای `JobInterval.Execute` (ساعتی) | تور کل جدول: `GetUserIdsBelowThreshold` + `GetLastByTitle(title)` گروهی؛ **فقط گذارها** — کاربری که state ثبت‌شده‌اش با موجودی فعلی می‌خواند فرمان نمی‌گیرد؛ یک خواندن batch از `GetVisibleByUsers(to_deactivate ∪ to_activate)` |
| `Evaluate(user_id)` | بعد از هر رخداد مالی همان پرداخت‌کننده — `RegisterReceipt` (هر دو Kind، در `finally` بعد از renewal)، `SettleWalletCore`، `ApproveCore`/`RejectCore`، `WalletApplication.Adjust` — همه داخل `IAccountSettlementGate.RunExclusively(payer)` | per-payer: `GetBalance(user_id)` + `GetLastByTitle(user_id, title)` (seek روی `IX_History_Title_Target`)؛ **همیشه اعمال می‌کند** (بدون skip)، History فقط وقتی گذارِ ثبت‌شده عوض شود |

فرمان Radius در هر دو مسیر best-effort است: تا ۳ تلاش با فاصله‌ی ۲ ثانیه، بعد `Log.Error` و **بدون ردیف History** — تور ساعتی دوباره می‌فرستد. هرگز به‌صورت خطای رد/تراکنش برنمی‌گردد. جزئیات: [Docs/15](15-payment-p2.md) تصمیم ۶.

## Multi-account delegation (تکلیف چنداکانتی)

- هر درخواست از طریق `IJobContext.Username/Target/UserId` زمینه‌ی «به‌نام چه کسی» را حمل می‌کند. کنترلر در `LoadJobContext(target)` آن را با `IAccessService` اعتبارسنجی می‌کند (`Docs/08`).
- **`IPlanApplication.OnRenewal`** و **`IPlanApplication.OnRenewalDelegation`**: رویدادهای استاتیک که هنگام تمدید فراخوانی می‌شوند و به لایه‌های دیگر (مثلاً انتخاب سرور برای زیرمجموعه) اجازه‌ی مداخله می‌دهند. در `PlanApplication` تمدید، مقدار بازگشتی `OnRenewalDelegation` بررسی می‌شود و اگر ناموفق باشد تراکنش rollback می‌شود.
- **`IJobContext.InjectJobContext(userId, username, target)`**: برای مسیرهای غیر-HTTP (مثل کال‌بک پرداخت) که زمینه به‌صورت دستی تزریق می‌شود (`PlanApplication.cs:165`).

## Transactions (تراکنش‌ها)

الگوی یکپارچه روی `*Repository.DbContext`:

```
await AccountRepo.Value.DbContext.BeginTransactionAsync();
try {
    // save wallet / renewal / history
    await AccountRadiusSrv.Value.SyncUserAndActive(account, renew);  // external call
    await AccountRepo.Value.DbContext.CommitAsync();
} catch {
    await AccountRadiusSrv.Value.DeactivateUsers([account.Username]); // rollback radius side
    await AccountRepo.Value.DbContext.RollbackAsync();
    throw;
}
```

مثال‌های واقعی:
- **تمدید**: `Backend/Application/Plan/PlanApplication.cs:265` (`BeginTransactionAsync`) → برش موجودی، ذخیره‌ی تمدید، فراخوانی `OnRenewalDelegation`، همگام‌سازی radius، commit.
- **فاکتور**: `Backend/Application/Billing/BillingApplication.cs:151` → ساخت/بستن فاکتور، ذخیره‌ی wallet + renewal، commit.
- **کال‌بک پرداخت**: `BillingApplication.cs:97` `PaymentCallback` — فاکتور را completed می‌کند سپس اکشن‌های تمدید تعویق‌یافته را با `PlanApp.Value.Renewal(accountId, walletId, action)` اجرا می‌کند.

> نکته‌ی مهم درباره‌ی rollback: چون فراخوانی radius یک عمل خارجی است، rollback صرفِ DB کافی نیست؛ به همین دلیل در `catch` یک `DeactivateUsers` برای برگرداندن وضعیت radius اجرا می‌شود.

## Renewal sequence (توالی تمدید)

```mermaid
sequenceDiagram
    participant U as User
    participant CTL as PlanController
    participant APP as PlanApplication
    participant CALC as PriceCalculator
    participant WAL as WalletRepository
    participant DEL as OnRenewalDelegation
    participant RAD as AccountRadiusSyncService
    participant DB as DbContext
    U->>CTL: POST /api/plan/renewal
    CTL->>APP: Renewal(target, count, days, gigs)
    APP->>CALC: CalculatePackage(plan_id, code, PlanCalcInput)
    APP->>WAL: GetBalance
    alt موجودی ناکافی
        APP->>APP: GenerateInvoice (action= t|u|d|g)
        APP-->>U: InvoiceCode (پرداخت)
    else موجودی کافی
        APP->>DB: BeginTransactionAsync
        APP->>WAL: Save Debit
        APP->>WAL: Save Renewal
        APP->>DEL: OnRenewalDelegation (انتخاب سرور)
        APP->>RAD: SyncUserAndActive(account, renewal)
        APP->>DB: CommitAsync
        opt failure
            APP->>RAD: DeactivateUsers (rollback radius)
            APP->>DB: RollbackAsync
        end
        APP-->>U: RenewalResult
    end
```

نوع action تمدید تعویق‌یافته: رشته‌ی `{target}t|{count}u|{days}d|{gigabytes}g` که در کال‌بک پرداخت parse می‌شود (`BillingApplication.cs:122`، `PlanApplication.cs:135-149`).
