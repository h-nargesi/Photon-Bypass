# Docs/12-current-state.md — Implementation state & starting points

> **English summary**: The customer-facing flow is functional: auth/JWT, account CRUD, renewal + card-to-card receipt billing (P2) with the admin receipt review and debt cascade (approve/reject, `Rejected` purchase rows, `Blocked` VPN accounts — Docs/15 review phase), dual-Radius + x-ui sync, the 60-min Quartz job, email notifications, the Telegram social channel (one-time-code chat binding + runtime channel selection — Docs/21), dynamic Roslyn pricing, and the role-based management panel on the single Portal host (users/servers/wallet/receipts admin — Docs/20). Incomplete: `SetOVpnCertificate` (throws `NotImplementedException`, deferred to the OpenVPN phase) and WhatsApp/Google-Auth (WhatsApp now needs only an adapter on the channel-neutral interface). For each gap there is a "where to start" pointer.

## Implemented / active (پیاده‌سازی‌شده)

- **Auth & JWT**: صدور/اعتبارسنجی توکن، `AccessService` چنداکانتی، فراموشی/بازنشانی پسورد (`Docs/08`).
- **Account CRUD**: get-user, full-info, edit-user, change-pass, history.
- **Renewal + Billing (P2)**: برآورد قیمت، تمدید با تراکنش، صدور فاکتور/شارژ (`pay`/`get-invoice`)، ثبت رسید کارت‌به‌کارت و تسویه کیف پول — درگاه و `payment-callback` در بازطراحی P2 حذف شدند (`Docs/04`, `Docs/08`, `Docs/15`).
- **بررسی رسید + آبشار بدهی (Docs/15 فاز بررسی، IDEAS 6)**: صف ادمین `/receipts` (تصویر/متن + موجودی)، `approve-receipt`/`reject-receipt`، آبشار دو-فازی (`DebtCascadeService`: باطل‌کردن جدیدترین خریدها تا پوشش کسری، مسدودکردن اکانت‌ها، بازگرداندن قدیمی‌اول با پول واقعی)، قاعده‌ی ردیف‌های شمرده‌شده، بن خرید D11، اطلاع رد (social-first/ایمیل).
- **Dual-Radius sync**: dispatch با keyed DI روی RadiusDesk و UserManager؛ `RunJob` موازی (`Docs/06`).
- **`JobInterval`** (Quartz، ۶۰ دقیقه): `UpdateTrafficData`, `NotifSendServices`, `DeactivateInvalidRadiusUsers`, `InactiveAbandonedUsers`, `CheckUserServerBalance`, و در انتها قاعده‌ی آستانه‌ی کیف پول (`WalletThresholdService.CheckAndApply`). شکست به‌روزرسانی ترافیک یا هر شاخه‌ی موازی فقط لاگ می‌شود و بقیه‌ی ساعت ادامه می‌یابد (Docs/15 تصمیم ۶، O1).
- **قاعده‌ی آستانه‌ی کیف پول (Docs/15 تصمیم ۶)**: تور ساعتی + ارزیابی رویدادیِ per-payer (`Evaluate(user_id)`) داخل `IAccountSettlementGate` بعد از ثبت رسید/تسویه کیف پول/تایید یا رد رسید/تراکنش دستی؛ فرمان Radius best-effort با retry (۳×/۲ثانیه)، History فقط در گذار.
- **Email**: فراموشی پسورد، گواهی، هشدار پایان (`EmailService`/`EmailHandler`).
- **کانال تلگرام (Docs/21)**: آداپتور واقعی `ISocialMediaService` با انتخاب runtime کانال (`SocialMediaOptions:Channel`)، اتصال chat با کد یک‌بارمصرف و دیپ‌لینک (`TelegramLink` + poller)، کد بازیابی/هشدارها به chat متصل (تلگرام‌اول، fallback ایمیل)، endpointهای پروفایل `telegram-link` و کارت اتصال فرانت. پیش‌فرض `Channel=None` (no-op) — فعال‌سازی استقرار: Docs/19 §۳-الف.
- **`PriceCalculator`** پویا (Roslyn): اسکریپت `PricingPlan.CalculatorCode` قرارداد typed `IPlanCalculator.Compute(PlanCalcInput) → PlanQuote` را پیاده می‌کند و یک‌بار per plan per process کامپایل می‌شود — ویرایش اسکریپت تا restart اعمال نمی‌شود (`Docs/05`، `Docs/29`).
- **Frontend**: صفحات اصلی Home/Login/Register/Forgot/Reset/Dashboard/History/Edit/Change-pass/Renewal/Payment + صفحات مدیریتی نقش‌دار `/users` `/servers` `/wallet` `/receipts` (Docs/20 فاز ۶؛ receipts lazy، Docs/15 فاز بررسی).
- **CRUD ادمین پلن خرید (Docs/33)**: صفحهٔ `/plans` + `/api/pricing-plan` (`list`/`save`/`delete`/`test`)؛ اعتبارسنجی اسکریپت هنگام ذخیره (`ValidateScript`، بدون کش)؛ جایگزینی کامل قلمروها در تراکنش؛ گاردهای حذف (پلن website / فاکتور)؛ **تستر محاسبه‌گر در ویرایشگر** (D10): اجرای پیش‌نویس textarea با کامپایل بدون کش روی ورودی دلخواه ادمین و نمایش کل `PlanQuote` با همان چک‌های قرارداد مسیر خرید.
- **پنل مدیریت نقش‌دار (Docs/20)**: نردبان نوع کاربر `PanelUser.[Type]` (Docs/40: Dependent < Customer < AccountCreator < Manager < Admin با قاعدهٔ مالکیت و ماتریس payer) + وضعیت دو-محوری `PanelUserStatus`/`VpnAccountStatus` (Docs/22 D12) + policyهای Manager/Admin، مدیریت کاربران، CRUD سرورها، تراکنش شفاف/تاریخچه کیف پول ادمین، غیرفعال‌سازی دووضعیتی — همه روی هاست واحد Portal.
- **سوییچر اکانت + احیا (Docs/31)**: لاگین/`get-user`/`full-info`/`vpn/accounts` همهٔ اکانت‌ها را با یک کوئری overview برمی‌گردانند (`Deactivated` هم هست — هدف تمدید احیا) + پرچم مشتق `planExhausted`؛ بج وضعیت (چهار وضعیت + «اتمام پلن») در منوی هدر و ردیف/کارت اکانت مدیریت؛ تمدید اکانت `Deactivated` آن را احیا می‌کند (CAS + re-provision)؛ داشبورد برای انتخاب غیر-Active نمای محدود می‌گیرد.
- **MSSQL schema + `TotalPlanState` view** (`Docs/09`).

## Stub / incomplete (نیمه‌کاره)

### `Backend/Admin` — پنل مدیریت: اجرا شد روی Portal (هاست جدا کنار گذاشته شد)

- **حل شد (Docs/20، فازهای ۱–۶ + غیرفعال‌سازی دووضعیتی ۲۰۲۶-۱۰-۱۹؛ محور نقش به‌روز با Docs/40 ۲۰۲۶-۱۲-۰۷)**: پنل مدیریت به‌جای هاست جدا، روی همان Portal با مدل نقش‌ها اجرا شد — امروز نردبان `PanelUser.[Type]` (Docs/40) با `set-type`، قاعدهٔ مالکیت و ماتریس payer (کیف مدیر برای وابسته) — policyهای `Manager`/`Admin`، مدیریت کاربران (`/api/user/*`)، CRUD سرورها (`/api/server/*`)، تراکنش شفاف/تاریخچه کیف پول (`/api/wallet/*`) و فرانت نقش‌دار (صفحات `/users`، `/servers`، `/wallet` با گاردهای manager/admin/canRenew).
- تصمیم D7 (Docs/20): **یک هاست واحد (Portal) + یک اپ Angular**؛ پروژه‌ی `Backend/Admin` عمداً خالی ماند (`Program.cs` + `AddAdminServices` خالی) و قرار نیست پر شود.
- توجه: `Backend/Administration/` یک پوشه‌ی یتیم با کنترلر خالی است و **در سولوشن نیست** — آن را با `Admin` اشتباه نگیرید.

### کانال اجتماعی — تلگرام پیاده شد؛ واتساپ = آداپتور آینده

- **تلگرام کامل شد (۲۰۲۶-۱۰-۲۱، Docs/21)**: `Backend/OutSource/TelegramMediaService.cs` + `TelegramUpdatePoller`/`TelegramLinkHandler` + کلیدهای DI در `OutSource/ServiceFactory.cs`. استب `SocialMediaService` حذف و با `NoopSocialMediaService` (کانال None) جایگزین شد؛ گیت‌های `#if SOCIAL` از رفته‌اند.
- **واتساپ باقی است ولی دیگر compile-gate ندارد**: کلید `SocialChannel.WhatsApp` رزرو شده؛ `ForgetPassword` مسیر موبایل را با پیام «موبایل هنوز پشتیبانی نشده است» رد می‌کند تا آداپتور برسد.
- **نقطه‌ی شروع واتساپ**: `Backend/OutSource/ServiceFactory.cs:55` — آداپتور جدید (الگوی `TelegramMediaService`، گیرنده از `PanelUserEntity.MobileNumber` بدون فلوی اتصال) + یک خط `AddLazyKeyedTransient`؛ هیچ تغییری در Application لازم نیست (امضاهای کانال‌خنثی).

### `SetOVpnCertificate` — `NotImplementedException`

`Backend/MikrotikRadius/Application/MikrotikDirectService.cs:165` فعلاً فقط اعتبارسنجی یوزرنیم را می‌کند و سپس `throw new NotImplementedException()`. این متد برای پخش گواهی روی NASهای ثانویه استفاده می‌شود (`AccountRadiusSyncService.GetOVpnCertificate` آن را صدا می‌زند).

**تصمیم (۲۰۲۶-۱۰-۱۸)**: پیاده‌سازی تا فاز پشتیبانی OpenVPN به تعویق افتاد. تا آن زمان کل مسیر گواهی پشت گیت T3 (`SupportsOvpnCert` = بیت `ServerFeature.Ovpn` + Mikrotik) بسته است — تا وقتی هیچ سروری آن بیت را نداشته باشد، این متد فراخوانی نمی‌شود (ممیزی: `Database/Ops/audit-server-ovpn-feature.sql`). هشدار: فعال‌سازی اشتباهی بیت روی realm چند-NAS → `NotImplementedException` (خطای ۵۰۰ خام). این متد فقط برای realmهای ۲+ NAS میکروتیک لازم است؛ realm تک-NAS بدون آن کار می‌کند.

**نقطه‌ی شروع**: همان فایل + `MikrotikDirectService.GetOVpnCertificate` (که گواهی را می‌سازد) به‌عنوان الگو برای SSH/`ProcessService`. همراه با `Architecture/TODO.md:64` (throttle گواهی) و `:61` (مدیریت گواهی‌های قدیمی) در همان فاز انجام شود.

### کانال ارتباطی پنل با سرورها — تانل SSH با کلید: پیاده‌سازی شد (۲۰۲۶-۱۱-۲۶)

سروری که API مدیریتی‌اش فقط روی loopback است (Docs/24 §5.1) از این مسیر با `Transport = SshTunnel` در دسترس است: کلید ed25519 + host key پین‌شده، یک جلسه‌ی SSH به‌ازای هر سرور در `ISshTunnelPool`، local port-forward روی loopback برای x-ui و User Manager، فرمان‌های RouterOS روی همان جلسه. تصمیم و مشخصات در [Docs/25](25-server-channel.md)؛ پیاده‌سازی در `Backend/ServerBridge/Tunnel/` (seam `ISshConnector`، `SshTunnelPool`، `ServerChannelProbe`)، `XuiPanel/WebService/IXuiHttpClientProvider.cs` و `Application/Management/ServerConnectionTester.cs`؛ SSH.NET 2026.0.0. ردیف بدون `Transport` همچنان مسیر مستقیم و با پسورد دارد. **چه چیزی آماده است**: قواعد اعتبارسنجی §4.6، `POST /api/server/test-connection` (گام‌های `tcp`/`host-key`/`auth`/`forward`/`service` + discover پین)، فرانت `/servers` (انتخابگر transport، تست فرم و ردیف، ثبت اثر انگشت کشف‌شده) و تست‌های واحد/قراردادی Docs/25 §6. **نقطه‌ی شروع کارهای باز** (Docs/25 §9): ردیف‌های seed سرور به شکل حالت تانل و بدون راز در SQL خام (§4.12)، مشاهده‌ی یک ساعت بی‌کاری worker با خط‌های استاندارد شروع/توقف در `events-*.log` (Docs/19 §۴)، و سناریوهای نشست واقعی PPP در اولین استفاده‌ی واقعی (§۶) — تست‌های اینتگریشن روی VMهای لوکال (`XuiPanelTunnelTest` روی `Xui-Test`، `MikrotikTunnelTest` روی `Mikrotik-Base` با fixture میکروتیکِ کاربر پنج‌policy، کلید تستی، `forwarding-enabled=local`) **سبز شده‌اند** (۲۰۲۶-۱۱-۲۷) — تأیید میزبان برای خروجی TCP و bind روی loopback در اولین انتشار ۲۰۲۶-۱۱-۲۹ پاسخ گرفت و بررسی‌های میزبان با D12 حذف شدند. `ISshConnection.Execute` از این پس برای فرمان ناموفق `false` برمی‌گرداند، نه exception (Docs/25 D10).

### تست اینتگریشن x-ui — VM لوکال تستی (Docs/23): پیاده‌سازی شد (۲۰۲۶-۱۱-۲۱)

لایه‌ی mock (`XuiApiMoq`/`ScriptedHandler` — لایه‌ی قرارداد سریع) سر جایش ماند. طبق Docs/23 هیچ تستی به سرور زنده وصل نمی‌شود و تنها مقصد اینتگریشن، VM لوکال VirtualBox با پنل تستی x-ui است.

**پیاده‌شده**: ران‌بوک ساخت VM + اسنپ‌شات `clean-test-state` (`Scripts/xui-test-vm.sh`)، `XuiPanelInitializer` قرینه‌ی `MikrotikInitializer` (poweroff → restore → start headless → چک آماده‌بودن HTTP)، و لایه‌ی تست با `XuiApiService` واقعی به VM — کلاس‌های `XuiPanel*Test` در `Backend/Tests/Facts/Xui/`: transport، چرخه‌ی کلاینت + چرخش UUID، onlines، سینک ترافیک (دلتا/epoch/rotation) و دیتاپلین VLESS واقعی (`VlessWsClient`)؛ همه تگ `Prerequisite=Vm` در collection سریال `XuiPanelTestCollection`. اجراها: ۲۰ تست سبز در دو اجرای پیاپی (۲۰۲۶-۱۱-۲۱)، کل لایه‌ی `Facts.Xui` ۸۳/۸۳ سبز شامل دیتاپلین (۲۰۲۶-۱۱-۲۲) و ردیف تانل `XuiPanelTunnelTest` (۲۰۲۶-۱۱-۲۷، Docs/25). دستور کار و تصمیم‌ها: Docs/23 §4؛ ردیابی در Docs/18.

### Google Auth — فاز ۵

در `README.md:298` به‌عنوان فاز ۵ لیست شده؛ در دکمه‌ی Login اشاره شده (`README.md:103`). هنوز پیاده‌سازی نشده.

### انتخاب پلن در فرم خرید (ایده ۱، بخش ۲) — بسته شد (Docs/34)

بسته شد ۲۰۲۶-۱۲-۰۴ ([Docs/34](34-renewal-plan-picker.md)): `GET /api/plan/plans` فهرست پلن‌های فعال گروه (با کرانه‌های محور) را می‌دهد؛ `renewal.component` قلمرو و پلن را به‌صورت **کارت** نشان می‌دهد (تمدید stale: قلمرو + پلن؛ تمدید معمولی: فقط پلن؛ خرید اول: قلمرو + پلن) و منوهای زمان/ترافیک/کاربر از کرانه‌های پلن انتخابی فعال/غیرفعال و مقداردهی می‌شوند — محور باز غیرفعال است و مقدار محاسبه‌شده را نشان می‌دهد. estimate دقیقاً مثل خرید قیمت می‌زند (realm دوباره‌انتخاب‌شده، state زنده، شاخهٔ خرید اول). اصلاحات جریان در همان سند: وضعیت `Completed` فاکتور تسویهٔ کیف، لغو نشدن خرید معلق با شارژ، سطر «تسویه بدهی قبلی». **CRUD ادمین پلن هم پیاده شد** (Docs/33: صفحهٔ `/plans` + `/api/pricing-plan`، اعتبارسنجی اسکریپت هنگام ذخیره با `ValidateScript` — بدون گارد «یک پلن فعال در گروه»، چون picker انتخاب را می‌کند).

**بسته شد** ۲۰۲۶-۱۲-۰۵ (Docs/36 D3/D4): محور bandwidth در فرم خرید — محور چهارم Mbps با پیش‌فرض از `PlanInfoModel.Bandwidth`؛ payloadهای estimate/ثبت آن را می‌فرستند (ردیفِ باز کاملاً رندر نمی‌شود).

### پهنای‌باند ترکیبی (burst) (ایده ۱۰) — بسته شد (Docs/37)

بسته شد ۲۰۲۶-۱۲-۰۵ ([Docs/37](37-combined-bandwidth-burst.md)): محور `BandwidthBurst` فقط در محاسبه‌گر زندگی می‌کند (`PlanQuote` required + قواعد `EnsureValid`)، جفت پایه/burst روی snapshot فاکتور (`QuoteBandwidthBurst`)، ستون `Renewal.RateLimitBurstInMeg`، هر دو view و خواندهای overview می‌رود؛ آداپتور User Manager محدودیت `limit-speed-{burst}Mb-{base}Mb` (بدون burst: `limit-speed-{base}Mb`) با threshold=پایه/time=20s می‌سازد و بخش پیکربندی `SyncUserAndActive` پشت قفل per-server (`user-manager-config:{id}`) اجرا می‌شود. دو باگ آداپتور هم در همین تغییر اصلاح شد: چک‌های «مضرب ۲۵»/«GB صحیح» حذف (نام‌ها از ۲۰۲۶-۱۲-۰۸ گیگابایت صحیح با برچسب محور هستند — Docs/37 D3) و هاردکد 2M_rate با مقدار واقعی جایگزین شد. seedهای Simorgh (repo جدا `panel-data`): ماهانه 4/8، بقیه بدون burst — هم‌پنجره با انتشار.

## Mapping to `Architecture/TODO.md`

`Architecture/TODO.md` با `[+]` (انجام‌شده) و `[ ]` (باقی‌مانده) نشانه‌گذاری شده. خلاصه‌ی وضعیت فعلی:

| آیتم | وضعیت فعلی | نقطه‌ی شروع |
|---|---|---|
| قفل برای ساخت آیتم مشترک (پروفایل/لیمیت) `[+]` | انجام‌شده | — |
| email required but mobile `[+]` | انجام‌شده | `AccountBusiness.SetFromModel` |
| handle null-value در front برای plan-info | باقی‌مانده | Frontend plan pages |
| logo/link در ایمیل‌ها | انجام‌شده | برندینگ CID + `{title}`/`{site_url}`/`{guide_url}`/`{ovpn_installer_url}` در هر ۵ جفت قالب (`EmailService.ApplyBranding` + `EmailHandler.Build`) |
| محدودیت ارسال ایمیل | انجام‌شده | `EmailSendLimiter` — سقف لغزان یک‌ساعته‌ی سراسری (`EmailOptions:MaxSendsPerHour`، پیش‌فرض ۵۰۰، صفر = نامحدود)؛ `DelayBetweenWarnings` همچنان throttle هر-اکانت است |
| غیرفعال‌سازی انتخاب زمان برای غیرمجازها | انجام‌شده (Docs/29) | پلن تعیین می‌کند کدام محور را مشتری انتخاب می‌کند (`PlanPurchase.EnsureAxis`)؛ `RenewalValidation` و `AllowMonthly` حذف شدند |
| تفکیک روزانه + زیپ لاگ | باقی‌مانده | Serilog config (`appsettings.json`) |
| ساده‌سازی کوئری‌های repo | باقی‌مانده | `Infrastructure/Repository/*` |
| human test (cloudflare) | باقی‌مانده | Frontend Login/Register (`README.md:101`) |
| امکان پرداخت | انجام‌شده | `BillingApplication` |
| حذف target از ورودی متدهای application | باقی‌مانده | `Application/*` |
| warning radius-inactivated در dashboard | باقی‌مانده | Frontend dashboard |
| اعتبارسنجی فیلد در فرانت هنگام ورود | باقی‌مانده | Frontend validators |
| تغییر سرور بر اساس نوع VPN توسط مشتری | باقی‌مانده | `Docs/06` + Frontend |
| تمدید با «اولین اتصال فعال شود» | باقی‌مانده | `SyncUserAndActive` در Mikrotik |
| **`SetOVpnCertificate`** | باقی‌مانده | `MikrotikDirectService.cs:165` |
| مدیریت گواهی‌های قدیمی میکروتیک | باقی‌مانده | `MikrotikDirectService` |
| خروجی List به‌جای Enumerable در tik4net | باقی‌مانده | `MikrotikRadius/ApiWrapper` |
| **پنل مدیریت سرورها** | انجام‌شده | پنل نقش‌دار روی Portal (Docs/20 فازهای ۱–۶) |
| راه‌اندازی واتساپ | باقی‌مانده (آداپتور روی کانال خنثی) | `OutSource/ServiceFactory.cs` + Docs/21 |
| انتخاب نوع اطلاع‌رسانی (ایمیل/تلگرام) | انجام‌شده | dispatch runtime در `ForgetPasswordByUsername` + `NotifSendServices` (Docs/21 D4–D6) |

## Phase mapping (فازها)

از `README.md:278-299`:

| Phase | وضعیت | یادداشت |
|---|---|---|
| 1. Web Site Core | جزئی | هسته‌ی وب OK؛ Unit Test هست؛ Cloudflare Human Test و FAQ ناقص. |
| 2. MySql Performance | باز | بهینه‌سازی MySQL radius. |
| 3. Fake Website | باز | نماد/ساماندهی/درگاه جعلی. |
| 4. Send WhatsApp Notif | تلگرام انجام شد؛ واتساپ باز | کانال اجتماعی با تلگرام فعال شد (Docs/21)؛ واتساپ = آداپتور روی کانال خنثی. |
| 5. Google Auth | باز | در دکمه‌ی Login اشاره شده. |
| 6. Other features | باز | — |

## Security TODOs (یادآوری امنیتی)

> فهرست کامل‌تر و اولویت‌بندی‌شده‌ی نقاط ضعف امنیتی/پرفورمنسی که در TODO نیستند: [Docs/14-defects-audit.md](14-defects-audit.md).

- **فایل پایه‌ی `appsettings.json` secret ندارد**: کلید JWT و ConnectionString دیتابیس فقط به‌صورت فیکسچر تستی در `appsettings.Development.json` (و `Backend/Tests/appsettings.json` برای هاست تست) می‌آیند؛ کلیدهای فقط-تست (`LocalDatabaseOptions:StructureFilesPath`/`DataFilesPath`، `VirtualBoxOptions:AppPath`) هم در پروژه‌ی تست هستند. مکانیزم پروداکشن: فایل `private/secrets.json` در vhost پلسک که با `AddPleskPrivateSecrets` per-key روی appsettings اولویت می‌گیرد و گارد حضورمحور `RequiredSettingsGuard` در همه‌ی environmentها حضور `Issuer:Code` و `LocalDatabaseOptions:ConnectionString` (و بیرون Development، ایمیل فعال کامل) را الزام می‌کند (`Portal/Basical/PleskSecrets.cs` و `Portal/Basical/RequiredSettingsGuard.cs`). ران‌بوک انتشار: [Docs/19-deploy-runbook.md](19-deploy-runbook.md). در مستندات فقط با نام کلید ارجاع داده می‌شوند.
- ~~**ادمین پیش‌فرض seed** در `Database/LocalDatabase/Account.sql` با یوزرنیم `admin` و هش ثابت~~ **حل شد**: seed حذف شد؛ ادمین اولین انتشار در زمان دیپلوی با پسورد واقعی اپراتور توسط `DeployCli` ساخته می‌شود (`Scripts/deploy.sh` — Docs/19).
- ~~**اعتبارسنجی توکن کال‌بک پرداخت**~~ **حل شد**: درگاه پرداخت و `payment-callback` در بازطراحی P2 کامل حذف شدند (پرداخت = کارت‌به‌کارت با ثبت رسید + تسویه، Docs/15)؛ دیگر کال‌بکی برای اعتبارسنجی وجود ندارد و علامت `// TODO: check token` از کد رفته است.
- **تزریق دستور در SSH**: با regex `^[ \-\.\w\d]+$` مهار می‌شود (`Docs/07`)؛ اگر مسیر جدیدی اضافه می‌کنید همین قاعده را حفظ کنید.
