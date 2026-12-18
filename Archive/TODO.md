# ممیزی ۱۴۰۵/۰۷ — نواقص کشف‌شده (خارج از بخش‌های پایین)
---------------------------------------------------------
> فهرست کامل با ارجاع `file:line`، شدت و مسیر اصلاح: [Docs/14-defects-audit.md](../Docs/14-defects-audit.md) (۶۴ مورد: C/H/M/L با فازهای اجرایی P0–P5). چک‌باکس‌ها آنجا پیگیری می‌شوند؛ اینجا فقط بحرانی‌ها و ترتیب فازها ثبت شده است. **این فایل از ۲۰۲۶-۱۲-۱۸ منجمد است** (پوشه‌ی `Architecture/` به `Archive/` منتقل شد): اقلام بازِ آن به `TODO.md` ریشه منتقل شده و دیگر اینجا به‌روز نمی‌شود؛ فقط برای سابقه بخوانید.

## بحرانی‌ها (P0/P1 — پول و داده)
[x] C1: کلید اشتباه Merge ترافیک → درج تکراری در هر سیکل sync (ServerManagementService.cs:223)
[x] C2: Bulk Save/Delete از تراکنش عبور نمی‌کند → rollback صورتحساب بی‌اثر (EditableRepository.cs:43)
[x] C3: جریان پرداخت فرانتند خراب — endpoint های غلط + isNumber روی string + invoice hard-code "10" (حل شد در فاز P2)
[x] C4: کد فاکتور MAX+1 → تداخل بین کاربران و عبور callback بین اکانت‌ها (WalletRepository.cs:66)
[x] C5: PaymentCallback غیر idempotent + پرداخت قبل از validation تمدید → پرداخت بدون تحویل پلن
[x] C6: هش پسورد پرتال بدون salt با SHA-512 (HashHandler.cs:12) — حل در P3: PBKDF2 با `PasswordHasher`

## ترتیب فازهای اجرایی
1. [x] P0 درستی جریان پول: C2, C4, C5, H8, H9, M15
2. [x] P1 داده ترافیک و job ها: C1, H18, M5, H16, H17, M18 + ایندکس‌های غایب (H20) — ایندکس‌ها در مجموعه‌ی fresh-install ادغام شدند؛ دیپلوی دستی ندارد (جزئیات در Docs/14)
3. [x] P2 پرداخت (بازطراحی، نه فقط اصلاح فرانتند): C3, M25 + کارت‌به‌کارت با ثبت رسید، خالص‌سازی کیف پول، وضعیت Verifying، قاعده آستانه (بک‌اند) — طراحی قطعی: [Docs/15-payment-p2.md](../Docs/15-payment-p2.md) + [peyment-P2.md](peyment-P2.md)
   - [x] چرخه اصلاح مسیر پول (۱۴۰۵/۰۷): M1 (قیمت بر روزهای مؤثر — تصمیم صاحب محصول)، M2, M3, M4, H19, M24, L1 + رفع race برداشت موازی تسویه (M28 در Docs/14)
4. [x] P3 احراز هویت و امنیت: C6, H1, H12, H5, H6, H7, M13, M14 — جزئیات اصلاحات در Docs/14
5. [x] P4 زیرساخت job و I/O: H2, H3, H4, M17, M19, M20, M21, M22 — جزئیات اصلاحات در Docs/14 (بدون تغییر دیتابیس؛ timeout ها از `ServerBridgeOptions` در appsettings)
6. [x] P5 باقی موارد متوسط/جزئی — **انجام شد (۱۴۰۵/۰۷)**: H10-H15 + M6-M12 + M16(ریسک پذیرفته‌شده) + M23 + M26 + M27 + L2/L3/L5/L6/L7(تعیین دامنه)/L9/L10/L11؛ M9/L4 منسوخ شدند؛ L8 defer. جزئیات اصلاحات در Docs/14
   - ایندکس‌های یکتا و ستون `Config` در مجموعه‌ی fresh-install (`Account.sql`/`Server.sql`) ادغام شدند؛ دیپلوی دستی ندارد؛ پوشه `data-protection-keys` در بکاپ گیرد (M12) — فقط تا پایان release فایل‌ها، Docs/20 D11)
7. [x] **کانفیگ سرورها به‌صورت فایل + مودال ماسک‌شده (۲۰۲۶-۱۲-۰۱، Docs/20 §۸ D7–D14)**: `IServerConfigStore` (`<id>.config`/`<id>.key` بیرون درخت سرو‌شده)، sweep یک‌باره‌ی ستون legacy (D10)، hydration در repository (D12)، `GET config`/`set-config`/`set-ssh-key`، مودال کانفیگ + آپلود کلید در فرانت؛ کلید خصوصی هرگز داخل کانفیگ (D5)
   - [ ] **release بعد**: ستون `Server.Config`، `ServerConfigProtection` + `ServerConfigProtectionWiring` و پوشه‌ی `data-protection-keys` حذف شوند وقتی همه‌ی استقرارها migration را گذراندند (Docs/20 D11)؛ `Database/LocalDatabase/README.md` و Docs/19 هم‌زمان به‌روزرسانی شوند

# تغییرات اولیه بعد از فازهای اصلاحات
---------------------------------------
[x] منبع حقیقت خود پنل است — بازبینی و تأیید ۲۰۲۶-۱۲-۰۴: MSSQL محلی حقیقت کسب‌وکار و x-ui آینه‌ی اجرا (نوشتن فقط پنل→x-ui، خواندن آمار فقط x-ui→پنل) — [Docs/13 §«منبع حقیقت»](../Docs/13-xray-integration.md)؛ sweep ساعتی فقط نام‌های دارای ردیف `PlanState` را خاموش می‌کند و کلاینت ناشناخته را هرگز لمس نمی‌کند (Docs/17 D17)؛ منبع حقیقت مصرف `TrafficData` محلی است، نه جدول session روتر (Docs/27 F4)؛ `TotalPlanState` منبع وضعیت پلن‌ها (`Database/LocalDatabase/README.md`)؛ مهاجرت از سرور قدیمی انجام شد (۲۰۲۶-۱۱-۳۰، تأیید مالک). نکته‌ی عملیاتی: sweep کلاینت دست‌ساز را پاک نمی‌کند — «پنل تنها نویسنده» تا وقتی x-ui در تولید دستی ویرایش نشود برقرار است.
[x] پشتیبانی از پلن v2ray — از مسیر x-ui انجام شد (تأیید ۲۰۲۶-۱۲-۰۴): `Backend/XuiPanel` در زنجیره‌ی DI (`AddXuiPanelServices`)، sync اکانت + چرخش UUID (Docs/16/Docs/17)، مدل ترافیک شمارنده‌ای + enforcement سمت سرور، لینک VLESS برای v2rayNG (`VlessLinkService`)، کانال SSH (Docs/25) و تست‌های اینتگریشن VM لوکال (`XuiPanel*Test`). تغذیه‌ی مستقیم دیتاپلین v2ray از RADIUS همان realm طبق Docs/17 D15 خارج از دامنه می‌ماند؛ پهنای باند روی x-ui اعمال نمی‌شود (بازمانده‌ی ایده ۱).
[ ] پشتیبانی از پلن amnezia
[x] کانال ارتباطی پنل با سرورها: تانل SSH با کلید ed25519 و host key پین‌شده (API مربوط به x-ui و User Manager از داخل local port-forward روی loopback) — پیاده‌سازی ۲۰۲۶-۱۱-۲۶: [Docs/25-server-channel.md](../Docs/25-server-channel.md) (فازهای ۰ تا ۴ج §8). کارهای باز همین‌جا و در Docs/25 §9: تست‌های اینتگریشن روی VMهای لوکال (§6)، ردیف‌های seed به شکل حالت تانل و بدون راز در SQL خام (§4.12)؛ تأیید میزبان: G1/G2 در اولین انتشار ۲۰۲۶-۱۱-۲۹ روی هاست پاسخ گرفت (Docs/25 D12) — باز مانده: مشاهده‌ی یک ساعت بی‌کاری worker (Docs/19 §۴)

# انتشار اولیه
---------------
[ ] بهتر کردن دیزاین فرانت - مخصوصا صفحه پیش پرداخت
[x] logo/link in email bodies (شاهد: برندینگ CID + `{title}`/`{site_url}`/`{guide_url}`/`{ovpn_installer_url}` در هر ۵ جفت قالب — `EmailService.ApplyBranding` + `EmailHandler.Build`)
[x] امکان غیرفعال کردن ثبت نام (Docs/20 فاز ۱ — `ManagementOptions:AllowRegistration` پیش‌فرض خاموش؛ گیت تک‌نقطه در `AuthApplication.Register` + endpoint عمومی `app-config` برای پنهان‌سازی UI؛ آیتم باز مانده: خط «فعال کردن ثبت نام» یعنی روشن‌کردن فلگ در زمان انتشار)
[x] امکان انتقال از سرور قدیمی (انجام شد ۲۰۲۶-۱۱-۳۰ همراه با اولین انتشار، تأیید مالک — بستن §5.3 و §5.4 در Docs/24)
[ ] غیرفعال کردن کیف پول

# مشاهده وضعیت توسط کاربر
---------------------------
[ ] use check-mark in home-page footer
[x] Check email send limit (`EmailSendLimiter` — پنجره‌ی لغزان یک‌ساعته، `EmailOptions:MaxSendsPerHour` پیش‌فرض ۵۰۰، صفر = نامحدود؛ reserve قبل از هر I/O شبکه)
[ ] handle null-value / null-result for plan-info / user-plan-state in front
[ ] فایلهای لاگ بصورت روزانه جدا شوند
[ ] زیپ کردن روزانه لاگها
[ ] ساده سازی دستورهای اجرای کوئری در ریپازیتوری‌ها
[x] human test — کپچای تصویری خودمیزبان + adaptive + rate-limit تفکیک‌شده روی ۴ endpoint بی‌نام auth (پلن `.kilo/plans/1792342359013-self-hosted-captcha-auth.md`؛ همان تسک دو باگ URL ازقبل موجود فرانت هم اصلاح شد: forgot-password → `/api/auth/forget-pass` و حالت forgotten تغییر پسورد → `/api/auth/reset-pass`)
[ ] Lockout per-account (شمارنده خطا per-username با backoff) — مکمل کپچای adaptive، به‌تصمیم مالک به تعویق افتاد (خارج از scope همان تسک؛ فقط این یادداشت)

# ثبتنامه، تمدید و پرداخت
---------------------------
[x] غیرفعال کردن انتخاب زمان در ورودی بغیر از کاربران مجاز — انجام شد با Docs/29: پلن تعیین می‌کند کدام محور را مشتری انتخاب می‌کند (`PlanPurchase.EnsureAxis`)؛ `RenewalValidation` و `AllowMonthly` حذف شدند
[ ] فعال کردن ثبت نام
[x] امکان پرداخت (کارت‌به‌کارت با رسید — فاز P2 انجام شد؛ `BillingApplication` بازنویسی + جدول `Invoice` + وضعیت Verifying + آستانه کیف پول: Docs/15)
[ ] حذف تارگت در ورودی متدهای اپلیکیشن
[ ] خارج کردن دسترسی دیتابیس لوکال در سرویس‌های ردیوس جهت استفاده از مزیت همزمانی کد
[ ] warning current account is radius-inactivated in dashboard
[x] بررسی صحت نام‌کاربری، ایمیل، موبایل زمان وارد کردن فیلد فرانت ثبتنام (۲۰۲۶-۱۲-۱۱ — Docs/49: موبایل/ایمیل از validator مشترک `MobileValidators` می‌گذرند (الگوی سخت بک `^(\+\d{2}|0)\d{10}$` + نرمال‌سازی ارقام فارسی/عربی در blur و submit)، ایمیل الزامیِ بی‌قیدوشرط به جفت «ایمیل یا موبایل» تبدیل شد و هر خطا feedback اختصاصی زیر فیلد می‌گیرد؛ اعتبارسنجی نام‌کاربری از قبل کامل بود (الگو + پیام length/invalid))
[ ] امکان تغییر سرور بر اساس نیاز نوع وی‌پی‌ان توسط خود مشتری
[ ] در زمان تمدید اگر یک پلن درحال اجرا وجود داشت، پلن جدید در میکروتیک بصورت «با اولین اتصال فعال شود» باشد.
[ ] پیاده سازی SetOVpnCertificate (به تعویق تا فاز پشتیبانی OpenVPN — تصمیم مالک ۲۰۲۶-۱۰-۱۸؛ فقط برای realmهای ۲+ NAS میکروتیک لازم است. آیتم‌های هم‌سفر: throttle گواهی خط ۶۴ و مدیریت گواهی‌های قدیمی خط ۶۱)

# مدیریت سرور
--------------
[ ] مدیریت گواهی‌های صادر شده قدیمی بدون استفاده در میکروتیک
[ ] استفاده از خروجی لیست بجای Enumerable در tik4net
[x] پنل مدیریت سرورها (Docs/20 فازهای ۱–۶ — پنل نقش‌دار روی همان Portal: مدیریت کاربران `/api/user/*`، CRUD سرورها `/api/server/*`، کیف پول ادمین `/api/wallet/*` + فرانت `/users` `/servers` `/wallet`؛ هاست جدا `Admin` کنار گذاشته شد D7)
[ ] throttle درخواست‌های ساخت/دانلود گواهی OVPN به‌ازای حساب (فاصله‌ی حداقلی قابل‌تنظیم؛ هر فراخوانی = یک نشست SSH + export روی روتر — پیگیریِ سؤال باز ۴ طرح T3)
[x] endpoint/UI پنل ادمین برای اصلاح دستی ظرفیت realm — داخل ویرایش قلمرو در `/servers` (`POST /api/realm/save`؛ null / 0 / مثبت). `SetRealmCapacityOverride` برای تست‌ها مانده و از UI صدا زده نمی‌شود.

# تکمیلی
---------
[x] راه‌اندازی بات تلگرام (Docs/21 — آداپتور تلگرام + poller + فلوی اتصال کد یک‌بارمصرف)
[x] انتخاب نوع اطلاع رسانی (ایمیل/تلگرام) — dispatch runtime: `SocialMediaOptions:Channel` + اولویت social-first با fallback ایمیل (Docs/21 D4–D6)
[x] اجباری بودن ایمیل یا مویایل (P5 — قاعده «ایمیل یا موبایل» در `AccountBusiness.SetFromModel` فعال شد)

# ایده ۱ — بازمانده‌های بازبینی شاخه `pricing-policy` (۲۰۲۶-۱۲-۰۲)
---------
[x] **انتخاب پلن در فرم خرید (بخش ۲)** — بسته شد ۲۰۲۶-۱۲-۰۴ (Docs/34): `GET /api/plan/plans` با کرانه‌های محور، picker کارتی قلمرو/پلن در `renewal.component`، منوی محورها از پلن، estimate هم‌ارز خرید (realm دوباره‌انتخاب‌شده، state زنده، شاخهٔ خرید اول) و اصلاحات جریان فاکتور/پرداخت (وضعیت `Completed` تسویهٔ کیف، لغو نشدن خرید معلق با شارژ، سطر بدهی).
[x] **CRUD پلن برای ادمین** — پیاده شد ۲۰۲۶-۱۲-۰۴ روی develop (Docs/33: صفحهٔ `/plans` + `/api/pricing-plan`، اعتبارسنجی اسکریپت هنگام ذخیره با `ValidateScript`، گاردهای حذف). باز: سقف ترافیک در `CK_PricingPlan_AxisRanges` (constraint فعلی فقط `DaysCeiling`/`BandwidthCeiling` را می‌بندد — `PricingPlan.sql`).
    [x] محور bandwidth در UI خرید (پلنِ مقید به bandwidth از فرم قابل خرید نیست) — بسته شد ۲۰۲۶-۱۲-۰۵ (Docs/36 D3/D4: محور چهارم Mbps با پیش‌فرض از `PlanInfoModel.Bandwidth`، payloadهای estimate/ثبت آن را می‌فرستند — `renewal.component.ts`).
[ ] تطبیق مبلغ رسید با واریز واقعی کارت‌به‌کارت — credit همیشه = payable لحظهٔ صدور؛ اضافه‌واریزی جایی ثبت نمی‌شود (Docs/34 «باز»).
[ ] سیاست انقضای فاکتور معلق — نقل‌قول snapshot است و فاکتور تا issue بعدی زنده می‌ماند (Docs/34 «باز»).
[ ] **بخش ۳** — رسید خودتأیید برای فاکتور تمدید ادمین و هدیهٔ خالص‌صفر (Docs/30).
[ ] محور پهنای باند روی x-ui اعمال نمی‌شود (`XuiEncoding` rate limit ندارد) — فقط User Manager؛ تا پیاده‌شدن، پلنِ دارای پهنای باند را به realmهای x-ui نبستن بهتر است.
[ ] `/users`: `openGroup` مقدار پیش‌فرض را قبل از `loadGroups()` حساب می‌کند (اولین بار select خالی).
    [x] label هاردکد `"website"` به‌جای عنوان گروه — در کد فعلی وجود ندارد (بازبینی ۲۰۲۶-۱۲-۰۵ از روی کد: مودال گروه `group.title` را از سرور رندر می‌کند — `users.component.html`؛ واژهٔ هاردکدی در `users.component.ts` نیست).
[ ] `POST /api/user-group/delete`: `Id ?? 0` ⇒ «پیدا نشد» به‌جای ۴۰۰.
    [x] حذف گروهی که `PricingPlan` دارد ⇒ FK violation (۵۰۰) به‌جای پیام دوستانه — رفع‌یافته (بازبینی ۲۰۲۶-۱۲-۰۵ از روی کد: `UserGroupApplication.Delete` پیش از حذف `AnyOfGroup` را چک می‌کند و پیام دوستانهٔ «این گروه پلن خرید دارد…» می‌دهد).
[ ] `EstimateResult` محور `Bandwidth` را به مشتری نمی‌دهد.
[ ] گزارش `/renewals`: مرتب‌سازی صعودی و صفحه‌بندی ندارد (سقف ۲۰۰).
[ ] **release بعد**: `RequiredSettingsGuard.RetiredKeyWarnings` (هشدار کلید `ManagementOptions:WalletDeactivationThreshold`) حذف شود.
[ ] **release بعد** (Docs/40): ستون‌های `PanelUser.Role`/`UserType` + constraintهای پیش‌فرضشان فیزیکی حذف شوند و اشاره‌های یک-release مستندات پاک شوند (الگوی Docs/20 D11؛ ستون‌ها از ۲۰۲۶-۱۲-۰۷ خوانده/نوشته نمی‌شوند).
[ ] تست‌های ازپیش‌خراب (مربوط به این بازبینی نیستند؛ بازتولید روی develop ۲۰۲۶-۱۲-۰۵: ۶ شکست از ۵۸ تست همین سه کلاس — ریشه‌ها در Docs/18 §۲ به‌روزرسانی ۲۰۲۶-۱۱-۲۹ هم درست ثبت شده‌اند): `VpnApplicationTest` ×۴ — `SendCertEmail` ×۲ + `DownloadVpnConfig` ×۲ با `NotImplementedException` از `SshHandlerMoq.Execute` در مسیر گواهی OVPN (از `GetOVpnCertificate` می‌گذرد؛ به `SetOVpnCertificate` ربط ندارد — آن متد به‌طراحی و به‌تعویقِ فاز OpenVPN NotImplemented است)، `AccountAppTest.EditUser_ByAnotherUser_WritesManagementHistory` (دادهٔ تست موبایل `+98916000006` فقط ۹ رقم بعد از `+98` دارد؛ الگو `^(\+\d{2}|0)\d{10}$` ۱۰ رقم می‌خواهد)، `SessionRadiusTest.CloseConnectionByUsername_SendsTheCommandUnderItsMenuPath` (وضعیت static مشترک: ۸ فرمان close-session به‌جای ۴).
