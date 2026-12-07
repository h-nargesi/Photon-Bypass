# مدل نوع کاربر نردبانی + قاعده‌ی پرداخت‌کننده‌ی تمدید ادمینی

> تصمیم‌های تأییدشده با کاربر (جلسه ۲۰۲۶-۱۲-۰۶ + اصلاحات ۲۰:۳۸). اجرا در شاخه‌ی جدید، کامیت‌های موضوعی، مستندات همراه کد.

## زمینه

انگیزه: خطای «این کاربر کیف پول ندارد!» در تمدید ادمینی برای کاربر وابسته (log 2026-12-06، `PlanApplication.PayingUser:1081`). ریشه: نوع کاربر در سه فیلد (`Role`/`UserType`/`Owner`) بدون ناورداری پخش شده و وضعیت «Owner + AllowSelfService» قابل ساخت است. راه‌حل: ادغام `Role`+`UserType` در یک ستون `Type` نردبانی + قانون مالکیت (ایده ۴).

## مرز دامنه (ایده ۴)

ایده ۴ دو بخش دارد و فقط بخش دوم به بعد موکول است:
- **مدل نوع کاربر** (چهار bullet، IDEAS.md:121–125): هسته‌ی همین تغییر — داخل دامنه. جریان «ساخت اکانت جدید» خودش موجود است (`NewAccount`، Docs/22)؛ این تغییر فقط گیت آن را با نردبان تعویض می‌کند، جریان جدیدی نمی‌سازد.
- **فیلد «پیشوند اکانت»** (IDEAS.md:127): تغییر بعدی — خارج از دامنه؛ ستونش الان اضافه نمی‌شود.

تغییر اسکیما در این دامنه دقیقاً یکی است: افزودن `PanelUser.Type` + backfill گاردشده + CHECK (بقیش بدون تغییر اسکیما — `ActorId` فاکتور/کیف از Docs/26 موجود است). حذف فیزیکی ستون‌های قدیمی `Role`/`UserType` عمدتاً release بعدی است (الگوی یک‌release‌ای).

## تصمیم‌ها (تأییدشده)

1. **نردبان مرتب** — یک مقدار واحد per user، سطوح بالاتر شامل پایین‌ترها:
   `Dependent=0(وابسته) < Customer=1(مشتری) < AccountCreator=2(اکانت‌ساز) < Manager=3(مدیر) < Admin=4(ادمین)`
2. **قانون مالکیت**: `Owner != NULL ⇒ Type = Dependent`. غیر وابسته هرگز مالک ندارد؛ زیردستانِ مدیر همیشه وابسته‌اند؛ سلسله‌مراتب مدیران تخت می‌شود (مدیرِ دارای مالک از این پس ساخت‌ناپذیر — در داده‌ی موجود وجود ندارد، گزاره‌ی کاربر). وابسته‌ی بی‌مالک مجاز است (پرداخت از کیف خودش).
3. **پرداخت‌کننده‌ی تمدید/خرید ادمینی** (بازنویسی `PayingUser`):
   | هدف | payer |
   |---|---|
   | وابسته با مدیر | کیف مدیر (resolve با `GetActiveUser(owner.Owner)`، رد دوستانه اگر نبود/غیرفعال) |
   | وابسته بدون مدیر | کیف خود هدف |
   | مستقل (Customer/AccountCreator/Manager) | کیف خود هدف |
   | خود ادمین | خودش |
   actor غیرادمین همچنان از کیف خودش می‌پردازد (مدیر برای زیرمجموعه — همگرا با ردیف اول: در هر دو حالت کیف مدیر). شاخه‌ی رد «این کاربر کیف پول ندارد!» حذف می‌شود.
4. **گیت‌های مالی می‌مانند روی payer نهایی**: کف D11 در صدور + چک تسویه «موجودی ≥ قیمت» بدون منفی (Docs/29) + ارزیابی آستانه/آبشار بدهی — همه روی payer (ایده ۱ خط ۷۳).
5. **قابلیت‌ها روی نوعِ ACTOR گیت می‌شوند، نه نوع هدف** (اصلاح ۲۰:۳۸): وابسته خودش اکانت نمی‌سازد ولی دیگران (مدیر/ادمین) برایش می‌سازند. پس:
   - `NewAccount` (خود یا از طرف): **actor.Type ≥ AccountCreator**. مدیر برای خود و زیردستانش؛ ادمین برای هر کس؛ Customer/Dependent اصلاً نه (حتی برای خود).
   - `Renewal` خودِ کاربر: actor.Type ≥ Customer. تمدید برای وابسته توسط مدیر/ادمین همیشه مجاز (actor قابلیت دارد).
   - Estimate همان گیتِ actor را آینه می‌کند (Docs/34: تخمین = خرید).
   - عملیات مالی خودِ کاربر (کیف/شارژ/رسید/تسویه در نمای self): actor.Type ≥ Customer.
6. **مهاجرت** (تصمیم نهایی ۲۰:۳۸ — بیت UserType کلاً نادیده؛ «همه مشتری»):
   `Type = CASE WHEN Role=2 THEN 4(Admin) WHEN Role=1 THEN 3(Manager) WHEN Owner IS NOT NULL THEN 0(Dependent) ELSE 1(Customer) END`
   یعنی تمام غیرمدیرهای بی‌مالک (با یا بدون AllowSelfService) → Customer — شروعِ قفل‌شده: هیچ کاربر فعلی نمی‌تواند اکانت جدید بخرد مگر ادمین با `set-type` به AccountCreator ارتقا دهد (انتخاب آگاهانه‌ی کاربر). **ثبت‌نام وب‌سایت همچنان `AccountCreator` می‌سازد** — اکانت اول یک NewAccount است و Customer سطح آن را ندارد؛ بدون این، قیف خرید سایت می‌میرد. این عدم‌تقارن (قدیمی=Customer، تازه=AccountCreator) آگاهانه است و در Docs/40 ثبت می‌شود. شمارش‌های پیش از اجرا (گزارش): مدیرِ دارای مالک (باید صفر باشد وگرنه CHECK fail)، کاربران بی‌مالکی که با Customer شدن قابلیت می‌گیرند/می‌بازند، موجودی‌ها (گزاره: هیچ‌کس موجودی ندارد).
7. **«پیشوند اکانت» ایده ۴ (IDEAS.md:127) → تغییر بعدی، خارج از دامنه.**
8. **مستندات**: نسخ IDEAS.md:72–77 («مدیر مالک پرداخت‌کننده نیست»، «بدون کیف متوقف شود») — اصلاحیه صریح + سند تصمیم جدید Docs/40.

## فرض‌های اجرایی (در بازبینی PR پرچم شوند)

- **`set-type`** جایگزین `set-role`+`set-self-service`. ادمین: هر کس جز خودش و جز مقدار Admin (Docs/20 D9). مدیر: فقط ارتقای وابسته‌های خودش به Customer یا AccountCreator (نه Manager) — ارتقا به‌طور اتمیک Owner را خالی می‌کند (اجبار قانون؛ = «مستقل کردن»). تنزل به Dependent و set-owner فقط ادمین؛ set-owner فقط هدفِ Dependent می‌پذیرد. گارد تنزلِ مدیرِ دارای زیرمجموعه‌ی فعال (موجود) حفظ شود.
- claims نقش JWT مقدار `Type.ToString()`؛ `AdminPolicy`/`RequireRole("Admin")` بی‌تغییر (توکن‌های ۱ ساعته‌ی قدیمی با re-login منقضی می‌شوند). مدل‌های کاربر به فرانت `type` + بولی‌های مشتق (`canRenew`/`canCreateAccount`/`isManager`/`isAdmin`) می‌دهند — فرانت نردبان را بازپیاده نمی‌کند.
- **تاریخچه/اعلان نیازی به تغییر ندارد (بررسی شد)**: `SaveAccountSuccessHistory` (PlanApplication.cs:821) با `Target = account.UserId` برای صاحبِ اکانت می‌نویسد + پسوند «(به درخواست {admin})» از `ActorId`؛ `NotifyRenewalSuccess` به owner؛ رخداد پولی کیف روی payer. الزام «وابسته فقط در تاریخچه ببیند» برآورده است.
- نکته‌ی پیش‌موجود (خارج دامنه، ثبت در Docs/40): Issuerِ ردیف History عمومی در تسویه از JobContext تزریق‌شده (=payer) می‌آید نه actor — زیبایی‌شناسی، با ActorSuffix/ActorId حسابرسی کامل است.

## کارها (به این ترتیب؛ هر گام = کامیت موضوعی)

### ۱. اسکیما + دامنه + مهاجرت
- `Database/LocalDatabase/PanelUser.sql`: ستون `Type TINYINT NOT NULL DEFAULT 0` در CREATE + بلوک گاردشده‌ی یک‌باره (الگوی Docs/09): افزودن ستون، backfill تصمیم ۶، سپس `CONSTRAINT CK_PanelUser_Type_Owner CHECK (Owner IS NULL OR Type = 0)`. ستون‌های `Role`/`UserType` این release فیزیکی می‌مانند (کد نمی‌خواند/نمی‌نویسد) — حذف release بعدی (الگوی JsonConfig/Docs/20 D11).
- `Backend/Domain/Account/Model/PanelUserType.cs` جدید (enum مرتب + کمکی `AtLeast`). `PanelUserEntity`: پراپرتی `Type`؛ حذف `Role`/`UserType` از انتیتی. حذف enumهای `AccountRole`/`UserTypes` پس از تبدیل همه‌ی ارجاع‌ها.
- `DeployCli/AdminSeeder.cs`: `Type = Admin`.
- تست سناریوی DB برای بلوک مهاجرت (کنار `ReceiptReviewRepositoryTest`، tier Mssql/Vm): ردیف owned→Dependent، manager→Manager، ownerless (با/بدون فلگ)→Customer، admin→Admin؛ CHECK نقض را رد کند. گزارش شمارش‌های تصمیم ۶ قبل از استقرار.

### ۲. لایه‌ی Application (بک‌اند)
- `PlanApplication`: بازنویسی `PayingUser` (تصمیم ۳)؛ گیت‌های actor در `NewAccount`/`Estimate` (تصمیم ۵)؛ `Renewal`/`SettlePurchase` پولی بدون تغییر (D11 و CheckMoneyNeed از قبل payer-محورند). `RenewalResult.Payer` دست‌نخورده (مکانیزم `payment?target={payer}` موجود).
- `SelfServiceGuard`: `EnsureSelfService`→`EnsureCanRenew` (actor.Type ≥ Customer در نمای self)؛ `ResolvePayingActor` استثنای on-behalf را نگه می‌دارد.
- `UserManagementApplication`: `Create` (پارامتر `Type`؛ مدیر همیشه Dependent می‌سازد)؛ `SetType` با ماتریس فرض‌ها؛ حذف `SetRole`/`SetSelfService`؛ `SetOwner` فقط Dependent؛ History/`InvalidateTargetArea` طبق الگوی موجود.
- `AuthApplication`: ثبت‌نام → `AccountCreator`؛ claims و مدل login/get-user بر اساس Type.
- `WalletApplication.EnsureHistoryAccess`: wallet-history خود = Type ≥ Customer؛ adjust ادمینی و تاریخچه‌ی عمومی بدون تغییر.
- تبدیل همه‌ی ارجاع‌ها: grep `AccountRole` (۴۵ فایل/۱۴۷ خط)، `UserTypes` (۵۲)، `.Role` (۱۱۹) — `AccessService`، `PanelUserRepository.cs:184` (چک بیتی `& 4` → Type)، SQL لیست کاربران.

### ۳. API + فرانت
- `Backend/Portal`: حذف `set-role`/`set-self-service`، افزودن `set-type` (Request DTO یک کلاس per فایل، AGENTS.md). مدل‌های `UserRowModel`/`UserOverviewModel`/`UserModel`: `type` + بولی‌های مشتق.
- `Frontend`: `users.service` → `setType`؛ منوی users.component (اکشن نوع + owner فقط برای وابسته‌ها)؛ گیت‌های داشبورد: تمدید = `canRenew`، تب اکانت جدید = `canCreateAccount` (هر دو قابلیتِ actor — Docs/38 الگوها). payment/renewal با `Payer` موجود — فقط labels. برچسب فارسی نوع‌ها: وابسته/مشتری/اکانت‌ساز/مدیر/ادمین.

### ۴. تست‌ها + مستندات (همان PR)
- به‌روزرسانی: `UserManagementTest`، `AuthAppTest`، `PayerSeparationTest` (وابسته‌ی دارای مدیر → کیف مدیر؛ وابسته‌ی بی‌مالک → کیف خود؛ مستقل → کیف خود؛ گیت‌های D11/تسویه روی payer)، `PlanApplicationTest.Renewal_AdminOnBehalf_*`، `WalletApplicationTest`، `users.component.spec.ts`، `renewal.component.spec.ts`، dashboard specs.
- جدید: ماتریس مجوزهای `SetType` + اجبار قانون (set-owner ردِ غیر وابسته؛ ارتقا Owner را خالی می‌کند؛ گارد تنزل مدیر)؛ گیت‌های actor تصمیم ۵ (Customer برای خود NewAccount رد؛ ادمین/مدیر برای Customer/Dependent مجاز)؛ مهاجرت (گام ۱).
- مستندات: **Docs/40 جدید** (نردبان، قانون مالکیت/سلسله‌مراتب تخت، ماتریس payer، گیت‌های actor، گیت‌های مالی روی payer، مهاجرت «همه مشتری» + عدم‌تقارن آگاهانه‌ی ثبت‌نام=AccountCreator، پیشوند→بعدی)؛ اصلاح IDEAS.md ایده ۱ (سطرهای ۷۲–۷۷ نسخ) + ایده ۴ (لینک Docs/40)؛ به‌روزرسانی AGENTS.md + Docs/26 (بند پیاده‌سازی) + Docs/20 + Docs/12 + Docs/18 §4.

## اعتبارسنجی

```bash
dotnet build Backend/Photon-Bypass.sln
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite!=Vm&Prerequisite!=Mssql'   # سریع
DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Backend/Photon-Bypass.sln              # کامل (لازم قبل از پایان)
cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless
yarn check-theme
```

## استقرار / خطرها

- ترتیب: SQL batch (deploy.sh) اول، publish بعد — بلوک گاردشده idempotent؛ گزارش شمارش‌های تصمیم ۶ قبل از اجرا.
- ریسک اصلی: شعاع تبدیل Role→Type (auth/claims/فرانت) — با PayerSeparation/UserManagement و رِد‌گرِپ کامل مهار می‌شود.
- Release بعدی: حذف فیزیکی `Role`/`UserType` + پاکسازی mentionهای یک‌release‌ای.

## خارج از دامنه

«پیشوند اکانت» (تغییر بعدی)، موجودی منفی/هدیه‌ی خالص‌صفر/خودتأییدی رسید (Docs/30 slice 3)، Issuerِ ردیف History (نکته‌ی پیش‌موجود).

## پیشنهادهای محصولی (اختیاری، غیرمسدودکننده — تصمیم جدا)

1. ستون/فیلتر «نوع» در لیست کاربران ادمین (پنج نوع).
2. نشان/فیلتر «وابسته بدون مدیر» در لیست کاربران — این کاربران فقط از مسیر ادمین قابل تمدید/تأمین‌اند و ادمین باید آن‌ها را ببیند.
3. برچسب‌های جریان ارتقا در منوی users («مستقل کردن») به‌صورت انتخاب سطح نردبان با تأییدِ از دست رفتن قابلیت هنگام تنزل.
