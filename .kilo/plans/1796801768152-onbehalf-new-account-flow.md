# طرح: جریان «ساخت اکانت جدید برای کاربر دیگر» — بستن TODO:28

> **English summary**: Close root `TODO.md:28`. The backend gates are already actor-based and the
> on-behalf purchase path (`new-account`/`estimate`/`plans` with `target`) is complete and tested — the
> gap is the UI: the first-purchase form is deliberately self-only, the target's prefix never reaches the
> form, and `suggest-username` has no target. Scope (confirmed by the owner): **admin + manager**,
> with two small additive backend changes: `TargetModel.AccountPrefix` on the targetArea wire and
> `?target=` on `suggest-username`. No change to any purchase gate.

## ۱. زمینه (نتیجهٔ بررسی ۲۰۲۶-۱۲-۰۹)

- TODO:28 (کامیت `94dbfad`): «دسترسی ساختن اکانت جدید باید روی actor بررسی شود و نه روی target…»
- **بک‌اند از قبل درست است**: گیت‌ها روی actor — `EnsureCanCreateAccount(actor)` و
  `EnsureNewAccountsAllowed(actor)` (ادمین معاف) در `Backend/Application/Plan/PlanApplication.cs:361/364`؛
  خرید ازطرف با `target` کار می‌کند و تست دارد (`PlanApplicationTest.cs:1691-1696`).
  تنها گیتِ target-محور، پیشوند مالک است — عمدی (Docs/42 D2).
- **شکاف واقعی در UI است**:
  - `renewal.component.ts:201-208` — `canStartNewAccount` شامل `(!target || target === current_user.username)`
  - `dashboard.component.ts:130-136` — `offersFirstPurchase` فقط self (خارج از دامنه می‌ماند)
  - `TargetModel` فقط Username/Fullname/Email دارد (`Backend/Application/Account/Model/TargetModel.cs`)؛
    مودال ادمین پیشوندِ ردیف لیست کاربران را موقع `setExternalTarget` دور می‌ریزد
    (`user-selector-modal.component.ts:106-117`)
  - `suggest-username` بدون target و با پیشوندِ خودِ actor (`PlanController.cs:41-49`, `PlanApplication.cs:98-109`)
  - سرویس‌های فرانت هیچ‌وقت target نمی‌فرستند (`renewal.service.ts:34-51`)

## ۲. تصمیم‌ها

1. **دامنه**: ادمین + مدیر (تصمیم مالک). مسیر مدیر-برای-وابسته، طراحیِ مستند است
   (Docs/40 D5 «وابسته را مدیرش یا ادمین سرو می‌کند»؛ Docs/42 D10).
2. **گیت UI روی actor، فقط از بولی‌های مشتق** (هرگز بازپیاده‌ی نردبان در فرانت):
   - شاخهٔ self (بدون target): `user_service.canCreateAccount` (نردبان + پیشوندِ خود — بدون تغییر)
   - شاخهٔ ازطرف (target خارجی): `user_service.isManager` (بولی مشتق `Type ≥ Manager` — ادمین را می‌پوشاند؛
     AccountCreatorِ لخت از UI اصلاً به target خارجی نمی‌رسد، پس این گیت دقیقاً مجموعهٔ قابل‌انتخاب است)
   - فریز سراسری هر دو شاخه: `(allow_new_account || isAdmin)` — معافیت ادمین، آینهٔ `EnsureNewAccountsAllowed`
   - شرط نمایش فرم برای target خارجی: **پیشوندِ target** (از wire) — بی‌پیشوند = فرم بسته + hint دوستانه
3. **دو تغییر افزایشی بک‌اند** (گیت‌های `NewAccount`/`Estimate` دست نمی‌خورند):
   - `TargetModel.AccountPrefix` → پیشوندِ هدف به فرم می‌رسد (مسیر مدیر: targetArea؛ مسیر ادمین: پاس‌دادن از ردیف لیست)
   - `GET /api/plan/suggest-username?target=` → پیشنهاد نام بر پایهٔ پیشوندِ مالک
4. **payer/threshold بدون تغییر**: فاکتور روی payer طبق Docs/40 D3، کف D11 روی همان payer؛
   `finishPurchase` از قبل به `/payment?invoice&target=payer` می‌رود (`renewal.component.ts:542-571`) — تغییری نمی‌خواهد.
5. **مستندسازی**: رکورد کوتاه شماره‌دار **Docs/44** + اصلاح ارجاع‌ها (الگوی Documentation-first).

## ۳. کارها (به همین ترتیب)

### A. بک‌اند — افزایشی

- **A1** `Backend/Application/Account/Model/TargetModel.cs` — `public string? AccountPrefix { get; set; }`
  (سیم: `accountPrefix`، camelCase، additive).
- **A2** دو سایت نگاشت:
  - `Backend/Application/Authentication/AuthApplication.cs:105-112` (login؛ ادمین همهٔ کاربران فعال را می‌دهد)
  - `Backend/Application/Account/AccountApplication.cs:50-64` (get-user؛ مدیر = وابسته‌ها + خودِ کاربر)
  - در هر دو: `AccountPrefix = entity.AccountPrefix`
- **A3** `IPlanApplication.SuggestUsername` → `SuggestUsername(string? target = null)`؛ پیاده‌سازی
  `PlanApplication.cs:98-109`: `ResolveActor()` → `EnsureCanCreateAccount(actor)` →
  `EnsureNewAccountsAllowed(actor)` → `owner = target ? GetOwnerUser(target) : actor` →
  `EnsureAccountPrefix(owner)` → `SuggestUsername(پیشوندِ owner)`.
- **A4** `PlanController.cs:41-49` — `[FromQuery] string? target` + `LoadJobContextAsync(target)`
  (آینهٔ `NewAccount` در همان فایل:186).

### B. فرانت‌اند — مدل/سرویس

- **B1** `Frontend/src/app/@models/data-model/user-info.ts:52-56` — `Target` += `accountPrefix?: string | null`.
- **B2** `user-plan-info.ts:19-29` — `RenewalRequest` += `target?: string` (برای estimate خرید اول؛
  DTOی Portal از قبل `Target` دارد — `Backend/Portal/Requests/RenewalRequest.cs:20`).
- **B3** `renewal.service.ts` — `plans(accountId?, realmId?, target?)` و `suggestUsername(target?)`.
  (`newAccount()` و `NewAccountRequest.target` از قبل موجودند.)
- **B4** `user-selector-modal.component.ts:106-117` — در شاخهٔ ادمین، `setExternalTarget` با
  `accountPrefix: row.accountPrefix` (ردیف `UserRowModel` آن را دارد). توجه: target خارجی بعد از
  get-user reload به self برمی‌گردد (رفتار موجود `setTraget` — بدون تغییر).

### C. فرانت‌اند — renewal.component

- **C1** `canStartNewAccount` (renewal.component.ts:201-208) بازنویسی:
  ```ts
  const target = this.user_service.targetName;
  const self = !target || target === this.current_user?.username;
  const actorMay = self ? this.user_service.canCreateAccount : this.user_service.isManager;
  const freezeAllows = this.allow_new_account || this.user_service.isAdmin;
  return actorMay && freezeAllows && (self || !!this.user_service.targetUser?.accountPrefix);
  ```
- **C2** `accountPrefix` getter (:213-215) target-aware: self → `current_user.accountPrefix`؛
  foreign → `user_service.targetUser?.accountPrefix` (prepend و compose/decompose suffix بی‌تغییر کار می‌کنند).
- **C3** `newAccount.target` در `loadNewAccountDefaults` (و ورود مجدد به حالت): نام target خارجی؛
  `estimateRequest()` (:607-621) و `submitNewAccount()` (:517-536) آن را می‌فرستند
  (`withoutUndefined` payloads شاخهٔ self را همان‌طور خالی نگه می‌دارد — Docs/34 D3: تخمین = خرید).
- **C4** `loadNewAccountDefaults`/`selectRealm`/`loadPlans` (:653-667) — plans و suggestUsername با target.
- **C5** قالب `renewal.component.html` — حالت new-account برای target خارجی همان ساختار؛
  targetِ بی‌پیشوند با actorِ مجاز: hint در `c-callout` (الگوی Docs/38): «برای ساخت اکانت جدید برای این
  کاربر، ابتدا ادمین باید پیشوند اکانت تعیین کند» + کلیدهای i18n جدید در `public/texts/renewal.json`
  (hint و در صورت لزوم caption دکمه/حالت). متن `unavailable` فعلی برای actor غیرمجاز می‌ماند.
- **C6** `decidePurchaseMode`/`onTargetMoved`/`switchMode` (:375-416) با گیت جدید هم‌راستا:
  target خارجی بدون اکانت → new-account (اگر مجاز+پیشوند)؛ toggle «renew|new-account» برای target
  دارای اکانت (خرید اکانت اضافی برای او — N اکانت، Docs/22)؛ ریستِ `newAccount.target/username`
  هنگام تعویض target.

### D. تست‌ها

- **D1** unit بک‌اند `PlanApplicationTest`: `SuggestUsername_TargetMatrix` — گیت actor (Customer رد)،
  گیت پیشوند مالک (بدون پیشوند → همان پیام دوستانه)، پایهٔ پیشنهاد = پیشوند مالک، معافیت ادمین از فریز.
- **D2** prefix روی wire: assert در `AuthAppTest` (targetArea لاگین) و تست get-user موجود (در صورت وجود؛
  وگرنه assert داخل همان کلاس‌ها).
- **D3** سناریو HTTP: نیمهٔ غایبِ `PayerSeparationTest.NewAccount_AnAccountCreatorBuysForItself_AnAdminBuysForADependent`
  (`PayerSeparationTest.cs:250` — نامش وعده می‌دهد ولی بدنه فقط خرید self را می‌سنجد): لاگین ادمین →
  `new-account` با targetِ دارای پیشوند → 2xx + فاکتور روی payer. (seed: target نیاز به prefix دارد.)
- **D4** فرانت specs: `renewal.component.spec.ts` — ماتریس ازطرف (باز/بسته با/بدون پیشوند، prepend از
  پیشوند target، payload با `target`، فراخوانی suggest/plans با target، hint بی‌پیشوند)؛
  `user-selector-modal.component.spec.ts` — عبور `accountPrefix` در setExternalTarget.
- **D5** Docs/18 §4 — ردیف‌های تست‌های جدید (حکم governance، در همان تغییر).

### E. مستندات (هم‌زمان با کد)

- **E1** **Docs/44** (کوتاه): جریان on-behalf فرم new-account — گیت actor (isManager/canCreateAccount)،
  منبع پیشوند target (TargetModel + ردیف لیست)، `suggest-username?target=`، payer/threshold بدون تغییر.
- **E2** اصلاح ارجاع‌ها: Docs/42 D8 («فرم فقط برای خودِ actor» → ازطرف هم، با prepend پیشوند target)؛
  Docs/08 (ردیف suggest-username + `?target=`، TargetModel)؛ AGENTS.md (ردیف قواعد خرید اول/پیشوند،
  یک جملهٔ on-behalf UI).
- **E3** TODO.md ریشه خط ۲۸ → `[x]` + یادداشت تاریخ و ارجاع Docs/44 (ردیف در شاخهٔ اصلی است؛
  اگر در شاخهٔ کار نیست، هنگام merge اعمال شود).

### F. اجرا

- کامیت‌های خرد موضوعی (قاعدهٔ AGENTS.md): (1) بک‌اند model/endpoint + تست‌های unit،
  (2) فرانت‌اند flow + specs، (3) سناریو/Docs.
- اعتبارسنجی: `dotnet build Backend/Photon-Bypass.sln`؛
  `dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite!=Vm&Prerequisite!=Mssql'` برای حلقهٔ سریع؛
  tiers کامل طبق Docs/18؛ فرانت: `yarn test --watch=false --browsers=FirefoxHeadless` (specs هدف) +
  `yarn check-theme` برای هر استایل جدید (c-callout).

## ۴. ریسک‌ها و حالت‌های لبه

- **پیشوندِ کهنه در سشن** (set-prefix توسط ادمین دیگر): بک‌اند در صدور با پیام دوستانه رد می‌کند
  (`EnsureAccountPrefix(owner)` + `ValidateVpnUsername`) — قابل قبول، فرم بعد از reload درست می‌شود.
- **Customerِ دارای targetArea؟** نمی‌شود: مالک فقط وابسته می‌سازد و وابسته Dependent است؛
  Customer بدون targetArea → مسیر UI ندارد. سازگار.
- **AccountCreator لخت**: از UI به target خارجی نمی‌رسد (targetArea ندارد) — بک‌اند D5 کامل می‌ماند؛
  گیت UI (`isManager`) فقط مجموعهٔ قابل‌انتخاب را می‌پوشاند.
- **targetArea ادمین در get-user فقط owned users است** (login همه را می‌دهد) — رفتار موجود؛
  مودال ادمین از user list می‌خواند، بی‌تأثیر بر این طرح.
- **D11 floor روی payer**: خرید برای targetِ زیر کف آستانه گروهش، حتی توسط ادمین، رد می‌شود —
  طراحی مستند (Docs/15 D11)، تغییر نمی‌کند؛ پیام بک‌اند کاربرپسند است.

## ۵. خارج از دامنه (صریح)

- کارت «خرید اکانت جدید» داشبورد برای target خارجی (`offersFirstPurchase` می‌ماند self-only).
- میانبر «ساخت اکانت» در منوی ⋮ صفحهٔ users (discoverability بعدی).
- بخش ۳ (رسید خودتأیید ادمین / هدیهٔ خالص‌صفر) — TODO جدا.
- تغییر گیت‌های بک‌اند `NewAccount`/`Estimate`/`PayingUser` — از قبل درست‌اند.
