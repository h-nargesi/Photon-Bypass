# Docs/00-index.md — Documentation map

> **English summary**: This index lists every file in the `Docs/` set with a one-line purpose and a "read this when…" table. Start here to pick the right file. Files are numbered to suggest a reading order (overview → deep technical → flows → state).

هر فایل این پوشه با یک عنوان انگلیسی و توضیحات فارسی نگاشته شده است. اگر برای بار اول مستندات را می‌خوانید، به‌ترتیب شماره‌ها پیش بروید. جدول «برای چه کاری این فایل را بخوان» به شما می‌گوید هر فایل را کِی باز کنید.

## Files

| # | File | One-line purpose |
|---|---|---|
| 00 | [Docs/00-index.md](00-index.md) | This map. |
| 01 | [Docs/01-overview.md](01-overview.md) | نگاه محصول: دو وب‌سایت، نقش‌ها، منابع خارجی، فازبندی. |
| 02 | [Docs/02-architecture.md](02-architecture.md) | پروژه‌های سولوشن، وابستگی‌ها، و ریشه‌ی DI. |
| 03 | [Docs/03-domain.md](03-domain.md) | Entityها، enumها، و قواعد کسب‌وکار (Business). |
| 04 | [Docs/04-application.md](04-application.md) | سرویس‌های Application، تراکنش‌ها، و `JobInterval`. |
| 05 | [Docs/05-infrastructure.md](05-infrastructure.md) | Repositoryها، Dapper، Entity events، و PriceCalculator. |
| 06 | [Docs/06-radius-integration.md](06-radius-integration.md) | همگام‌سازی Radius دوگانه (RadiusDesk + UserManager). |
| 07 | [Docs/07-server-bridge.md](07-server-bridge.md) | موتور SSH/Process/Script روی سرورها. |
| 08 | [Docs/08-portal-api.md](08-portal-api.md) | جدول کامل endpointهای REST. |
| 09 | [Docs/09-database.md](09-database.md) | اسکیمای MSSQL، view کلیدی `TotalPlanState`، و دیتابیس Radius. |
| 10 | [Docs/10-frontend.md](10-frontend.md) | خلاصه‌ی اپ Angular 19. |
| 11 | [Docs/11-business-flows.md](11-business-flows.md) | سناریوهای end-to-end (ثبت‌نام، تمدید، ترافیک و …). |
| 12 | [Docs/12-current-state.md](12-current-state.md) | پیاده‌سازی‌شده در برابر نیمه‌کاره + نقطه‌های شروع. |
| 13 | [Docs/13-xray-integration.md](13-xray-integration.md) | ادغام با دیتاپلین x-ui: adapter جدید، منبع حقیقت، مدل ترافیک. |
| 14 | [Docs/14-defects-audit.md](14-defects-audit.md) | ممیزی نواقص/امنیت/پرفورمنس خارج از TODO با اولویت‌بندی P0–P5. |
| 15 | [Docs/15-payment-p2.md](15-payment-p2.md) | طراحی فاز P2: پرداخت کارت‌به‌کارت + رسید + کیف پول (تصمیمات، مدل داده، قرارداد API). |
| 16 | [Docs/16-multi-server-panel.md](16-multi-server-panel.md) | ثبت تصمیمات پنل چند-سرور: رنیم FreeRadius→RadiusDesk، الگوی dispatch کلید سوم x-ui، نگاشت هویت، چرخش UUID؛ بازها و probe. |
| 17 | [Docs/17-xui-traffic.md](17-xui-traffic.md) | بستن T1/T2 پنل چند-سرور: مدل ترافیک دلتای x-ui (D5–D8)، لنگر/حقیقت تصمیم روی Renewal (D6/D14)، enforcement سمت سرور (D13)، کلکتور و ماتریس probe. |
| 18 | [Docs/18-test-coverage.md](18-test-coverage.md) | حاکمیت پوشش تست: دستورات سنجش پوشش، مبنای اندازه‌گیری per-assembly، نقشه‌ی traceability نیازمندی→تست و شکاف‌های شناخته‌شده (جایگزین TestPlan.md). |
| 19 | [Docs/19-deploy-runbook.md](19-deploy-runbook.md) | ران‌بوک اولین انتشار روی هاست Plesk: تولید secretها از صفر، `private/secrets.json` + گارد، نصب دیتابیس از ابتدا، publish با FTP دستی و تأیید. |
| 20 | [Docs/20-admin-panel-roles.md](20-admin-panel-roles.md) | پنل مدیریت: مدل نقش‌ها (D1–D13)، ماتریس دسترسی، نقشه راه ۶ فازه (نقش/auth → تفکیک payer → تراکنش ادمین → مدیریت کاربران → CRUD سرور → فرانت نقش‌دار). |
| 21 | [Docs/21-social-media-telegram-channel.md](21-social-media-telegram-channel.md) | کانال اجتماعی: `ISocialMediaService` خنثی به کانال + انتخاب runtime، اتصال چت تلگرام با کد یک‌بارمصرف، اولویت تلگرام در ریست/هشدار با fallback ایمیل. |
| 22 | [Docs/22-panel-user-vpn-split.md](22-panel-user-vpn-split.md) | تفکیک `Account` به `PanelUser` + `VpnAccount` (D1–D14): چند اکانت VPN برای هر کاربر، قواعد یوزرنیم D3، خرید با انتخاب realm، مهاجرت stale، دو محور وضعیت. |
| 23 | [Docs/23-xui-local-test-vm.md](23-xui-local-test-vm.md) | انزوای تست (D1–D5): ممنوعیت قطعی تست روی سرور زنده، حذف ارجاع به زیرساخت اجرایی، تنها مقصد اینتگریشن x-ui = VM لوکال VirtualBox با پنل تستی + دستور کار اجرا. |
| 24 | [Docs/24-server-capacity-realm-title.md](24-server-capacity-realm-title.md) | ظرفیت بایت‌محور + عنوان realm (D1–D7): `Server.CapacityBytes` به بایت (فقط فرم ادمین گیگابایت می‌گیرد)، `Realm.Title` متن نمایشی سرور برای مشتری و ماندن `Realm.Name` برای ادمین، پاک‌سازی `FRIENDLY_NAME`؛ ماتریس نمایش و موارد بازِ زمان ثبت اولین سرورها. |
| 25 | [Docs/25-server-channel.md](25-server-channel.md) | کانال ارتباطی پنل با سرورها (D1–D12): یک جلسه‌ی SSH با کلید ed25519 و host key پین‌شده به‌ازای هر سرور؛ API مربوط به x-ui و User Manager از داخل local port-forward روی loopback؛ `Transport` روی هر ردیف سرور، استخر جلسه‌ها، اعتبارسنجی، تست اتصال ادمین، بررسی‌های میزبان در اولین انتشار (D11: خروجی TCP، bind روی loopback، طول عمر worker) که روی میزبان پاسخ گرفت و با D12 حذف شد، پیش‌نیازهای سمت سرور، طرح تست و ترتیب اجرا؛ پیوست A متن کامل برنامه‌ی اثبات C# و پیوست B گزارش اجراهای آن روی میزبان‌های تولید — **پیاده‌سازی‌شده در کد (۲۰۲۶-۱۱-۲۶؛ §۲.۱ انحراف‌ها)؛ اولین انتشار ۲۰۲۶-۱۱-۲۹: G1/G2 روی میزبان پاسخ گرفت (D12)؛ باز مانده: مشاهده‌ی یک ساعت بی‌کاری worker (Docs/19 §۴)**. |
| 26 | [Docs/26-admin-renewal-payer-exception.md](26-admin-renewal-payer-exception.md) | مشخصات استثنای پرداخت در تمدید توسط ادمین: تفکیک عامل/پرداخت‌کننده/هدف، پرداخت از کیف کاربر هدف، ماندن موجودی روی آستانهٔ گروه، `ActorId` برای حسابرسی. |
| 27 | [Docs/27-user-manager-session-sync.md](27-user-manager-session-sync.md) | رکورد حادثه و تصمیم User Manager (۲۰۲۶-۱۱-۲۹): چرا `current-con-state` خطا داد یا ۳۵ تا ۶۰ ثانیه طول کشید و چرا `JobInterval` حدود ۷۵ ثانیه در `UpdateTrafficData` می‌ماند (جدول ۱۵۵هزار ردیفی session که هر `print` فیلترشده سمت روتر scan می‌کند، پنجره‌ی sync تا قدیمی‌ترین session باز، توکن per-server)؛ واقعیت‌های تأییدشده‌ی RouterOS (literal `T` در API درست و در کنسول غلط؛ counters جدا از session)؛ تصمیم‌ها (ماندن literal API، حذف شبانه‌ی sessionهای بسته + `optimize-db` روی روتر) و طرح اجرای مرحله‌ای جلسه‌ی بعد — **فقط ثبت تصمیم، کد تغییر نکرده**. **جلسه‌ی دوم (probeها، §۹–§۱۰):** با NAS ساختگی در کد تست (`Backend/Tests/Initializer/FakeNas*.cs`) روی `Mikrotik-Base` (7.20.6): UM از یک Accounting-Start تنها session می‌سازد؛ پاک‌سازی sessionهای بسته تمرین شد (۱۰ هزار ردیف در ۳٫۸s، `user monitor` بدون تغییر)؛ **روی 7.20.6 فیلتر تاریخ API صفر ردیف می‌دهد ولی literal quoted کنسول درست است (F5 — نسخه‌محور؛ روی VM04 بازبینی شود)**؛ stall اتصال دوم تانل (§۱) در ۹ variant بازتولید نشد — فقط کد تست و مستندات تغییر کرد. **جلسه‌ی سوم (۲۰۲۶-۱۱-۳۰، §۱۱):** سقف ۵ثانیه‌ای توکن برای خواندن داشبورد، job بدون آن سقف، اعمال تغییر بدون توکن، تأخیر ۵دقیقه‌ای `JobInterval` و try/catch دور `UpdateTrafficData`، تست pin شکل literal. **جلسه‌ی چهارم (۲۰۲۶-۱۱-۳۰، ظهر؛ §۶ گام ۱):** پاک‌سازی شبانه روی VM04 نصب و زمان‌بندی شد (scheduler `um-session-cleanup`، backup و خط پایه‌ی `user monitor` گرفته شد). **اولین اجرا ۲۰۲۶-۱۲-۰۱ ۰۴:۰۰ همان روز فقط-خواندنی تأیید شد (§۶ گام ۱):** ۱۶۰۵۱۶ → ۲۳۳۸۹ سشن، هیچ ردیف قدیمی‌تر از cutoff نماند، ردیف‌های فعال و شمارنده‌ها سالم، فایل اصلی SQLite به 3.8MiB rebuild شد — حذف و vacuum روی 7.21.4 دیده شدند (رکورد زیرساخت؛ خط لاگ اسکریپت بازیابی‌ناپذیر، `db-size` = فایل اصلی + WAL). باز: کش وضعیت اتصال، پنجره‌ی sync. |
| 28 | [Docs/28-pricing-groups.md](28-pricing-groups.md) | گروه‌های کاربری (ایده ۱، بخش ۱): عضویت هنگام ساخت، آستانه روی گروه صاحب کیف، حذف خواندن `OldUser`. |
| 29 | [Docs/29-pricing-plans.md](29-pricing-plans.md) | پلن خرید، نقل‌قول فاکتور، و پرداخت ادمین از کیف کاربر هدف. |
| 30 | [Docs/30-idea-1-execution.md](30-idea-1-execution.md) | طرح اجرای ایده ۱: تصمیم‌های بسته، چهار بخش، و وضعیت پیاده‌سازی روی شاخهٔ `pricing-policy`. |
| 31 | [Docs/31-account-switcher-statuses-revival.md](31-account-switcher-statuses-revival.md) | سوییچر اکانت: فهرست همهٔ اکانت‌ها (D1)، وضعیت مشتق «اتمام پلن» (D2)، احیا با تمدید برای `Deactivated` و اصلاح Docs/22 D12 (D3)، ناحیهٔ دسترسی (D4) و نمای محدود داشبورد (D5). |
| 32 | [Docs/32-error-management.md](32-error-management.md) | مدیریت پیام خطاها (D1–D4): مدل دومرحله‌ای خطا، یکسان‌شدن wire هر دو کانال پاسخ (camelCase — میدلور از `JsonOptions` میدلور MVC می‌خواند)، سطح لاگ از کلاس استثنا، `Developer` فقط در Development، حذف `MessageMethod` مرده و متن دوستانهٔ ۴۲۹. |
| 33 | [Docs/33-pricing-plan-admin-crud.md](33-pricing-plan-admin-crud.md) | صفحهٔ مدیریت پلن خرید (CRUD ادمین): `/plans` + `/api/pricing-plan`، اعتبارسنجی اسکریپت هنگام ذخیره (`ValidateScript` بدون کش)، بدون گارد «یک پلن فعال در گروه» (picker بخش ۲ انتخاب را می‌کند)، `Name`/گروه فقط هنگام ساخت، گاردهای حذف (پلن وب‌سایت/فاکتور/قلمروها). |
| 34 | [Docs/34-renewal-plan-picker.md](34-renewal-plan-picker.md) | بستن شکاف بخش ۲ ایده ۱: endpoint فهرست پلن‌ها، کارت‌شدن قلمرو/پلن، منوی محورها از کرانه‌های پلن، برابری کامل estimate با خرید، و اصلاحات جریان فاکتور/پرداخت (وضعیت فاکتور تسویهٔ کیف، لغو نشدن خرید معلق با شارژ، سطر بدهی). |
| 35 | [Docs/35-money-unit-standard.md](35-money-unit-standard.md) | استاندارد واحد پول (D1–D8): تومان در ذخیره/سیم (بدون مهاجرت — جداول مالی خالی)، همه‌ی نمایش‌ها ۱:۱ از `printMoney`، تنها استثنا ستون موجودی لیست کاربران ادمین به هزارتومان با برچسب واحد، ورودی‌های تومان، فرمول محاسبه‌گر تومانی + refresh یک‌باره، سقف ۱۰۰میلیون، جمع موجودی BIGINT. |
| 36 | [Docs/36-renewal-axis-ui.md](36-renewal-axis-ui.md) | محورهای دکمه‌ای فرم تمدید + محور پهنای‌باند (D1–D6): کامپوننت مشترک `AxisButtonsComponent` (نوار رنگی زمان/ترافیک + دکمه‌های پخش‌شدهٔ کاربران/پهنای‌باند، تک‌ردیف با اسکرول افقی)، ماندن الگوی D9 برای محورهای باز و پنهان‌شدن ردیف bandwidth وقتی باز است، محور چهارم با پیش‌فرض از `PlanInfoModel.Bandwidth`، فیکس بیرون‌زدگی کارت‌ها + tint خانوادهٔ سایدبار. |
| 37 | [Docs/37-combined-bandwidth-burst.md](37-combined-bandwidth-burst.md) | پهنای‌باند ترکیبی (ایده ۱۰، D1–D10): محور burst فقط در محاسبه‌گر، snapshot فاکتور + ستون Renewal + viewها، limitation ترکیبی User Manager (threshold=پایه/time=20s)، قفل write پیکربندی، حذف چک‌های ۲۵/GB و هاردکد 2M، گارد refresh پیش-burst، seedهای Simorgh 4/8. |
| 38 | [Docs/38-coreui-ui-unification.md](38-coreui-ui-unification.md) | یکپارچه‌سازی تم CoreUI (TODO:16 بسته ۲۰۲۶-۱۲-۰۶، D1–D9): فازهای ۱–۹ الگوهای فیلد، callout، سوییچ، رنگ، پوستهٔ جدول و گارد `yarn check-theme` را بستند. فاز ۱۱ (نان‌ریزه و `c-progress` ظرفیت) اجرا نشد. |
| 39 | [Docs/39-first-auth-activation-deadline.md](39-first-auth-activation-deadline.md) | تمدید با اولین اتصال (ایده ۷، D1–D12): تفسیر «مهلت فعال‌سازی» (تسویهْ deadline را به‌عنوان ExpirationDate اولیه می‌نویسد؛ job ساعتی یک‌بار از end-time روتر تصحیح می‌کند — اصلاح D16 با نویسندهٔ دوم)، پرچم پلن + مهلت روی quote snapshot، پروفایل دوقلوی `-fa`، رد تمدید روی pending (D5)، اجرای مهلت توسط sweep موجود بدون کد جدید، گیت‌های نمایش pending («شروع نشده») و سه رد x-ui. |
| 40 | [Docs/40-user-picker.md](40-user-picker.md) | انتخاب‌گر کاربر سمت سرور برای فرم‌های مدیریت. |
| 40 | [Docs/40-user-type-ladder.md](40-user-type-ladder.md) | نردبان نوع کاربر پنل و ماتریس پرداخت‌کننده‌ی on-behalf. |
| 42 | [Docs/42-account-prefix.md](42-account-prefix.md) | پیشوند نام کاربری VPN و گیت ساخت اکانت جدید. |
| 43 | [Docs/43-form-validation-feedback.md](43-form-validation-feedback.md) | اعتبارسنجی مشترک موبایل/ایمیل و نمایش feedback فرم. |
| 43 | [Docs/43-history-admin-all-records.md](43-history-admin-all-records.md) | تاریخچه‌ی همه‌ی کاربران برای ادمین و جست‌وجوی صفحه‌بندی‌شده. |
| 43 | [Docs/43-on-demand-traffic-sync.md](43-on-demand-traffic-sync.md) | همگام‌سازی درخواستی مصرف و قواعد تازه‌خوانی در تسویه. |
| 44 | [Docs/44-onbehalf-first-purchase.md](44-onbehalf-first-purchase.md) | خرید اول برای target دیگر و قواعد actor/payer. |
| 45 | [Docs/45-renewal-payment-scenarios.md](45-renewal-payment-scenarios.md) | مشخصات محصولی تمدید خودکار/اعتباری، پیش‌پرداخت بدهی، رسید و Gift، آستانه‌ی شخصی، رد و Blocked؛ تصمیم‌های قطعی و موارد باز. |
| 46 | [Docs/46-migration-traffic-rebaseline.md](46-migration-traffic-rebaseline.md) | اصلاح baseline ترافیک گروه مهاجرت و مسیرهای مصرف. |
| 47 | [Docs/47-renewal-payment-technical-design.md](47-renewal-payment-technical-design.md) | طراحی فنی مکمل Docs/45: محاسبه و ثبت مبلغ رسید، گذار فاکتور، تسویه‌ی پیش‌پرداخت، آبشار و sweepِ سازنده‌ی Blocked؛ API، تست‌ها و ریسک‌های فنی باز. |

## Read this file when…

| You want to… | Read |
|---|---|
| Understand the product in plain terms | [01-overview](01-overview.md) |
| Add/rename a project or wire a new DI registration | [02-architecture](02-architecture.md) |
| Add/change an entity, enum, or business rule | [03-domain](03-domain.md) |
| Add a use-case or a background job | [04-application](04-application.md) |
| Add a repository or change data access | [05-infrastructure](05-infrastructure.md) |
| Work with RadiusDesk or Mikrotik UserManager | [06-radius-integration](06-radius-integration.md) |
| Write/debug a NAS script or SSH command | [07-server-bridge](07-server-bridge.md) |
| Add/verify an HTTP endpoint | [08-portal-api](08-portal-api.md) |
| Change the DB schema or understand plan-state math | [09-database](09-database.md) |
| Change a frontend page/route | [10-frontend](10-frontend.md) |
| Trace a real user journey (register → renew → warn) | [11-business-flows](11-business-flows.md) |
| Find a stub to implement | [12-current-state](12-current-state.md) |
| Understand the Xray/x-ui data-plane integration plan | [13-xray-integration](13-xray-integration.md) |
| Find/prioritize a defect, security, or performance issue | [14-defects-audit](14-defects-audit.md) |
| Implement/verify the P2 payment flow (card-to-card, receipt, wallet) | [15-payment-p2](15-payment-p2.md) |
| Continue the multi-server panel / x-ui adapter work (D1-D4 decisions, open T1-T5) | [16-multi-server-panel](16-multi-server-panel.md) |
| Implement/verify the x-ui traffic model, collector, per-dataplane decision reads (D5-D14) | [17-xui-traffic](17-xui-traffic.md) |
| See test coverage status / find coverage gaps / know which tests cover a flow | [18-test-coverage](18-test-coverage.md) |
| Deploy to the Plesk host / manage production secrets (`private/secrets.json` + guard) | [19-deploy-runbook](19-deploy-runbook.md) |
| Implement/verify the admin-panel roles roadmap (Role/SelfService, payer separation, wallet adjust, user management, server CRUD) | [20-admin-panel-roles](20-admin-panel-roles.md) |
| Implement/verify the panel-user ↔ VPN-account split (multi-account, realm choice, per-account status) | [22-panel-user-vpn-split](22-panel-user-vpn-split.md) |
| Build/extend the local x-ui test VM and its integration tests, or check what test targets are allowed | [23-xui-local-test-vm](23-xui-local-test-vm.md) |
| Set a server capacity, show a realm name to a customer, or seed a server through raw SQL | [24-server-capacity-realm-title](24-server-capacity-realm-title.md) |
| Review the implemented SSH key + tunnel channel to the x-ui hosts and MikroTik (User Manager) — what is in code, what is still open (VM-tier tests, first publish) — or check what a server needs before it can be onboarded | [25-server-channel](25-server-channel.md) |
| Understand how user-facing errors travel (the two-level model, both transports, log levels) or add/verify an error message | [32-error-management](32-error-management.md) |
| Debug the slowness of `current-con-state` or of the hourly `UpdateTrafficData` on a User Manager realm, filter sessions by date (API vs console literal), clean up sessions on the router without touching usage counters, seed User Manager sessions without a PPP client (fake NAS), measure the session table on the test VM, or check whether a second API connection stalls a bulk read over the tunnel | [27-user-manager-session-sync](27-user-manager-session-sync.md) |
| List the pricing group's plans for the purchase flow, render the realm/plan card picker, drive the axis menus from a plan's bounds, or check the estimate/invoice/payment flow fixes (wallet-settled invoice status, top-up no longer killing a pending purchase, the debt line) | [34-renewal-plan-picker](34-renewal-plan-picker.md) |
| Render the renewal form's axis rows (ribbon/spread buttons), extend the form with the bandwidth axis, or touch the choice-card styles (overflow fix, sidebar tint) | [36-renewal-axis-ui](36-renewal-axis-ui.md) |
| Show, take or store a money amount (the Toman unit standard, the hezar-toman users-list column, the bigint balance sums) | [35-money-unit-standard](35-money-unit-standard.md) |
| Add or read the burst rate (the calculator axis, the invoice/renewal columns, the User Manager limitation, the per-server config lock, the pre-burst refresh guard) | [37-combined-bandwidth-burst](37-combined-bandwidth-burst.md) |
| Execute one of the 11 CoreUI-unification phases, touch a form/field pattern, a theme color, a table's chrome, a hint, or check which phases already ran | [38-coreui-ui-unification](38-coreui-ui-unification.md) |
| Build, price, settle, monitor or display a first-auth plan (the flag, the deadline, the -fa profile twin, the activation read-back, the pending gates, the x-ui refusals) | [39-first-auth-activation-deadline](39-first-auth-activation-deadline.md) |
| Gate a panel-user capability, change a user's type, attach/detach an owner, or resolve the payer of an on-behalf purchase (the ladder, the ownership rule, the payer matrix, the set-type matrix, the migration) | [40-user-type-ladder](40-user-type-ladder.md) |
| Base, set, clear or gate a new VPN username's prefix (the namespace root, the AllowNewAccount sales freeze, set-prefix, the settlement's no-base rule, the renewal form's suffix field) | [42-account-prefix](42-account-prefix.md) |
| Sync one account's usage on demand (the fresh stacking input of a settlement, the dashboard refresh button, the data-plane ability rule that keeps the server kind hidden, the per-realm token shared with the worker) | [43-on-demand-traffic-sync](43-on-demand-traffic-sync.md) |
| Buy a first account on behalf of another user (the renewal form's on-behalf new-account mode, its actor-gated UI, the target's prefix on the targetArea wire, the target-aware suggestion, the payer semantics) | [44-onbehalf-first-purchase](44-onbehalf-first-purchase.md) |
| Decide the product behavior for threshold-based renewals, customer receipts, admin approval/rejection, and account availability below the floor | [45-renewal-payment-scenarios](45-renewal-payment-scenarios.md) |
| Fix the migration cohort's traffic history (the stacking input from the decision source, the re-baseline command and its per-cohort formulas, the divergence alarm, the subId round-trip on x-ui client writes) | [46-migration-traffic-rebaseline](46-migration-traffic-rebaseline.md) |
| Implement the technical design for the renewal/payment scenarios (wallet accounting, receipt transitions, settlement, cascade, sweep, API and tests) | [47-renewal-payment-technical-design](47-renewal-payment-technical-design.md) |

## Related legacy docs

- `Architecture/structure.md` — original DDD layer sketch (cross-linked to `Docs/02`).
- `Architecture/analyse.md` — original page-by-page external-resource analysis (cross-linked to `Docs/08`/`Docs/11`).
- `Architecture/TODO.md` — original backlog (mapped in `Docs/12`).
- `README.md` — original Persian feature list and phase plan.
