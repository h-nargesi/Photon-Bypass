# 40 — نردبان نوع کاربر + قاعدهٔ مالکیت: تصمیمات

> **English summary**: Decision record for the panel-user type ladder (idea 4's type half):
> `Role`+`UserType` collapsed into one ordered `PanelUser.[Type]` column —
> `Dependent(0) < Customer(1) < AccountCreator(2) < Manager(3) < Admin(4)` — with
> `AtLeast` as the single gate helper (D1). The ownership rule (D2): `Owner != NULL ⇒
> Type = Dependent`, enforced by `CK_PanelUser_Type_Owner` and the application — the
> manager hierarchy is flat, an owned non-dependent is unconstructible, an ownerless
> dependent is legal and pays from its own wallet. The payer matrix (D3) rewrites
> `PayingUser`: a dependent **with** a manager pays from that manager's wallet (live
> resolution, friendly refusal when missing/inactive), every other target pays from its
> own; the former «این کاربر کیف پول ندارد!» refusal is gone. Actor gates (D5):
> `NewAccount` and the first-purchase estimate need an `AccountCreator` or above;
> financial gates (D11 floor, money-need, threshold cascade) stay on the resolved
> payer (D4). The migration (D6) maps every pre-existing ownerless non-manager to
> **Customer** — the UserType bits are deliberately ignored, a locked start — while
> website registration lands on **AccountCreator** (deliberate asymmetry: the first
> purchase is a new account). `set-type` replaces `set-role`+`set-self-service` (D7).
> The account-prefix half of idea 4 landed separately (Docs/42).

منبع: `IDEAS.md` ایده ۴ (بخش نوع‌ها) + بازبینی `Docs/26`/`Docs/29`. سند اجرا: plan
`.kilo/plans/1796586603218-user-type-ladder.md`. پیاده‌سازی: ۲۰۲۶-۱۲-۰۷.

## ۱. زمینه — چرا

خطای «این کاربر کیف پول ندارد!» روی تمدید ادمین برای یک کاربر وابسته: نوع کاربر بین
سه فیلد (`Role`، `UserType`، `Owner`) پخش شده بود بدون هیچ ناوردایی. حالت
«دارای مدیر + AllowSelfService» ساختنی بود (و در داده‌های تست هم ساخته می‌شد!) ولی
معنای پولی‌اش مبهم: تمدید ادمین به کیفِ خودِ کاربر می‌زد، تمدید مدیر به کیف مدیر.
همچنین `Estimate` هرگز `PayingUser` را صدا نمی‌زد — تخمین ۲۰۰ می‌داد ولی خرید ۴۰۰
(نقض Docs/34 «تخمین = خرید»).

## ۲. تصمیم‌ها

### D1 — نردبان مرتب ✅

یک مقدار پارامتری per کاربر: `Dependent=0 < Customer=1 < AccountCreator=2 <
Manager=3 < Admin=4`؛ هر سطح، قابلیت‌های سطح پایین‌تر را دربر دارد. مقایسه فقط از
طریق `PanelUserTypeExtensions.AtLeast` — هرگز مقایسهٔ خام در call site. `Role` و
`UserType` از انتیتی حذف و enumها (`AccountRole`/`UserTypes`) قلع شدند؛ ستون‌های DB
این یک release فیزیکی می‌مانند (الگوی JsonConfig/Docs/20 D11: هیچ خواندن/نوشتنی).

### D2 — قاعدهٔ مالکیت (سلسله‌مراتب تخت) ✅

`Owner != NULL ⇒ Type = Dependent`. غیروابسته هیچ‌وقت مدیر ندارد؛ زیرمجموعهٔ مدیر
همیشه وابسته است؛ «مدیرِ دارای مدیر» غیرساختنی است (ادمینِ تنها استثنا — D9).
`set-owner` فقط هدفِ Dependent می‌پذیرد. **وابستهٔ بی‌مالک مجاز است** (مشتری‌ای که
مدیرش جدا شده) و از کیف خودش می‌پردازد. نگه‌دارندهٔ این ناوردایی: `CK_PanelUser_Type_Owner`
+ اعتبارسنجی application (پیش از CHECK با پیام دوستانه).

### D3 — ماتریس payer تمدید/خرید on-behalf ✅

بازنویسی `PlanApplication.PayingUser` (docs قبلی: «کیف هدف» / «مدیر مالک پرداخت‌کننده
نیست» — هر دو منسوخ):

| target | payer |
|---|---|
| وابستهٔ دارای مدیر | کیف مدیر (resolve زنده: `GetActiveUser(owner.Owner)`؛ نبود/غیرفعال‌بودن مدیر = ردِ دوستانهٔ «مدیر این کاربر در دسترس نیست…») |
| وابستهٔ بی‌مالک | کیف خود target |
| مستقل (Customer/AccountCreator/Manager) | کیف خود target |
| خود ادمین | خودش |

actor غیرادمین همیشه از کیف خودش می‌پردازد (مدیر برای زیرمجموعه — با سطر اول همگرا).
شاخهٔ رد «این کاربر کیف پول ندارد!» حذف شد. `Estimate` هم حالا `PayingUser` را resolve
می‌کند تا نامتغیر Docs/34 حفظ شود. مالکیت فاکتور = payer (`GetByCodeOwner`)؛ پس در
حالت «کیف مدیر» خودِ مدیر فاکتور را می‌بیند/تسویه می‌کند — همان سازوکار `payment?target=`.

### D4 — گیت‌های مالی روی payer نهایی ✅

کف خرید D11 (issue) + چکِ «موجودی ≥ قیمت» بدون منفی (Docs/29) + آستانه/کاسکید بدهی
(`WalletThresholdService.Evaluate`) — همه روی payerِ resolve‌شده اجرا می‌شوند؛ یعنی در
حالت payer=مدیر، ارزیابی آستانه به خود مدیر می‌خورد (پیامد پذیرفته‌شده). `SettleWallet`
نیز در نمای self گیت Customer دارد؛ on-behalf از قبل برای ادمین باز است.

### D5 — گیت‌های قابلیت روی actor (نه target) ✅

- `NewAccount` (خود یا on-behalf): **actor.Type ≥ AccountCreator**. مدیر برای خود و
  زیرمجموعه؛ ادمین برای همه؛ Customer/Dependent اصلاً (حتی برای خودشان).
- تمدیدِ خود کاربر: actor.Type ≥ Customer (گیت self-view در `ResolvePayingActor`).
  تمدیدِ وابسته توسط مدیر/ادمین همیشه مجاز (actor قابلیت را دارد).
- `Estimate` آینهٔ همین گیت‌ها (Docs/34): تخمین خرید اول هم گیت AccountCreator دارد.
- عملیات مالی خودِ کاربر (کیف/top-up/رسید/تسویه در نمای self): ≥ Customer؛ برای
  وابسته ۴۰۳ دوستانه («دسترسی به امکانات مالی برای این حساب فعال نیست!»).

مدل‌های user به فرانت `type` + بولی‌های مشتق (`canRenew`/`canCreateAccount`/
`isManager`/`isAdmin`) می‌دهند — فرانت نردبان را بازپیاده نمی‌کند؛ گارد روت
`selfServiceGuard` → `canRenewGuard`، تب اکانت‌ جدید/دکمهٔ خرید = `canCreateAccount`.

### D6 — مهاجرت «همه‌جا مشتری» + عدم‌تقارن عمدی ثبت‌نام ✅

`Type = CASE WHEN Role=2 THEN 4 WHEN Role=1 THEN 3 WHEN Owner IS NOT NULL THEN 0
ELSE 1 END` — کل بیت‌های `UserType` **نادیده** (بیت‌های بازنشستهٔ ۱/۲ مقدار ذخیره‌شده
دارند؛ AllowSelfService با `≥ Customer` جایگزین شده). «شروعِ قفل‌شده»: هیچ کاربر فعلی
اکانت جدید نمی‌خرد مگر ادمین با `set-type` به AccountCreator ارتقایش دهد — انتخابِ
آگاهانهٔ مالک. **ثبت‌نام وب‌سایت AccountCreator می‌سازد** — خرید اول یک NewAccount است و
Customer آن سطح را ندارد؛ بدون این، قیف خرید سایت می‌مُرد. این عدم‌تقارن
(قدیمی=Customer، جدید=AccountCreator) عمدی است. شمارش‌های گزارش‌ای قبل از استقرار
(با SQL در `PanelUserTypeMigrationTest` تثبیت شده): مدیرِ دارای مالک (باید صفر باشد)،
کاربران بی‌مالکی که با Customer شدن قابلیت می‌گیرند/می‌بازند، موجودی‌ها.

### D7 — `set-type` جایگزین `set-role` + `set-self-service` ✅

ادمین: هرکس جز خودش (D9) و هر مقداری جز Admin. مدیر: فقط ارتقای زیرمجموعه‌های خودش
به Customer یا AccountCreator — ارتقا اتمیک `Owner` را خالی می‌کند («مستقل کردن»؛
قاعدهٔ D2). تنزل به Dependent و `set-owner` فقط ادمینی؛ گارد تنزلِ مدیرِ زیرمجموعهٔ
فعال (Docs/20 §3) حفظ شد. JWT claim نقش = `Type.ToString()` — `ManagerPolicy`/
`AdminPolicy` بی‌تغییر (توکن‌های ~۱ساعته با re-login منقضی می‌شوند؛ مهاجرت توکن لازم نیست).

### D8 — تاریخچه/اعلان بدون تغییر ✅ (بررسی‌شده)

`SaveAccountSuccessHistory` با `Target = account.UserId` می‌نویسد + پسوند
«(به درخواست {admin})» از `ActorId`؛ `NotifyRenewalSuccess` به owner؛ رخدادهای پولی
روی payer. «وابسته فقط در تاریخچه می‌بیند» برقرار است. **نکتهٔ پیش‌موجود (خارج از
دامنه، همینجا ثبت):** Issuer ردیف عمومی History در تسویه از payerِ تزریق‌شده در
JobContext می‌آید نه actor — کامل‌ترین حسابرسی از `ActorId`/پسوند درمی‌آید؛ آرایشی.

### D9 — ادمین همچنان تک و بی‌مسیر ارتقا ✅

Docs/20 D9 بدون تغییر: ساخت/ارتقا به Admin رد؛ تغییر نوع/مالک/وضعیت خود رد.

## ۳. رابط‌ها و داده

- `PanelUser.[Type] TINYINT NOT NULL DEFAULT 0` + بلوک guard یک‌بارهٔ backfill +
  `CK_PanelUser_Type_Owner` (Docs/09 «مهاجرت داده»). ستون‌های `Role`/`UserType` فیزیکی
  می‌مانند — حذف release بعدی همراه پاک‌سازی اشاره‌های یک-release.
- حذف: `AccountRole`، `UserTypes`، `SetRoleRequest`، `SetSelfServiceRequest`،
  متدهای `SetRole`/`SetSelfService`، endpointهای `set-role`/`set-self-service`،
  `toggleSelfService` فرانت و سوییچ «کاربر مستقل» فرم ساخت.
- افزودن: `PanelUserType` + `AtLeast`، `SetTypeRequest`، `POST /api/user/set-type`
  (ManagerPolicy)، فیلد `type` در `UserModel`/`UserRowModel`/`UserOverviewModel`/
  `TargetAreaModel` + بولی‌های مشتق، `type`/`canCreateAccount` در فرم خرید فرانت.
- `AdminSeeder`: seed ادمین با `[Type]=4`؛ سناریوهای DB و mockها طبق نگاشت D6.
- «پیشوند اکانت» ایده ۴ (نیمهٔ دیگر آن) جدا پیاده شد (Docs/42) — از دامنهٔ این سند
  خارج بود و روی همین نردبان نشسته است (`AccountPrefix`).

## ۴. باز

- حذف فیزیکی `Role`/`UserType` + پاک‌سازی اشاره‌های یک-release (با الگوی Docs/20 D11)
  در release بعدی.
- نکتهٔ Issuer/History (D8) — اگر روزی حسابرسی کامل خواسته شود.
- گزینه‌های محصول اختیاری طرح (فیلتر/جستجو بر اساس نوع در لیست کاربران) — پیاده
  نشد؛ ستون نوع برای ادمین هست.
