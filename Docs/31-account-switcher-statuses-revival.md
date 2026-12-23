# ۳۱ — سوییچر اکانت: همهٔ اکانت‌ها، بج وضعیت و احیا با تمدید

> **English summary**: Decision record of 2026-12-03 for the account switcher (header dropdown), the status badges and the revival renewal. **D1** — the switcher lists **every** VPN account of the selected user, `Deactivated` included: the operator reported "only accounts with plans show" because the abandonment lifecycle (plan spent + 40 idle days → local `Deactivated` + radius removal) and panel deactivation hide those accounts from `GetVisibleByUser`. **D2** — a fifth, *derived* display state «اتمام پلن» (label chosen by the operator): the latest plan's time or traffic is spent while the stored status is still `Active` — the same predicate the abandonment lifecycle uses; the four stored statuses (`Active`/`Suspended`/`Blocked`/`Deactivated`) keep their own badge whatever the plan says. **D3** — renewal **revives** a `Deactivated` account, amending Docs/22 D12 ("Deactivated is terminal"): issuance accepts it, the settlement flips it back through a `SetStatusFrom(Deactivated→Active)` CAS move and re-provisions it (`SyncUserAndActive`/`MigrateUserRealm`; the 40-day sweep deleted the radius user and both adapters upsert). **D4** — the access area (`CheckAccountAccess`) keeps `Deactivated` account ids reachable; the application layer still refuses service operations on them. **D5** — the dashboard shows its limited view (status notice, no per-account widgets) for any non-`Active` selection instead of erroring on every account-scoped endpoint. Login, `full-info` and `/api/vpn/accounts` all answer through **one** overview read (`GetAccountsOverview` + `UserVpnAccountModel.Of`) that also carries the new `planExhausted` flag; `RealmTitle` joined the overview SQL.

**وضعیت:** پیاده‌شده، ۲۰۲۶-۱۲-۰۳. همهٔ مسیرها (backend، frontend، دسترسی، احیا) با تست mock/DB-scenario پوشش داده شدند (§۶).

---

## ۱. مسئله و مشاهدهٔ عملیات

عملیات گزارش کرد: «در لیست اکانتهای یک کاربر که در منو قابل مشاهده است فقط اکانتهایی که پلن دارند نمایش داده می‌شود؛ در حالی که باید همه نمایش داده شود تا بتواند آن را تمدید کند.» و پرسید آیا «غیرفعال» با اکانتی که ترافیک/زمانش تمام شده فرق دارد — و اگر بله، حالت پنجم نمایش داده شود.

بررسی کد:

- هیچ فیلتری روی «پلن داشتن» در هیچ‌کدام از لیست‌ها نیست. چیزی که از منو حذف می‌شود اکانت‌های `Deactivated` هستند — `GetVisibleByUser` فقط `Deactivated` را کنار می‌گذارد (`VpnAccountRepository`).
- اکانت با پلنِ تمام‌شده، «غیرفعال» نیست: وضعیت ذخیره‌شده‌اش `Active` می‌ماند، در منو هست و قابل تمدید است؛ فقط کلاینتش روی دیتاپلین با sweep ساعتی خاموش می‌شود. **پس پاسخ پرسش: بله، فرق دارند** — و «اتمام پلن» یک وضعیت مشتق است، نه ستون دیتابیس.
- راه‌های رسیدن به `Deactivated`: (۱) چرخهٔ رهاشدگی — پلن تمام + ۷ روز بی‌استفاده → غیرفعال روی دیتاپلین؛ +۴۰ روز → `Deactivated` محلی + حذف از Radius (`AccountMonitoringService.InactiveAbandonedUsers`)؛ (۲) غیرفعال‌شدن کاربر پنل؛ (۳) دستور مدیر. مسیر (۱) همان چیزی است که «فقط اکانت‌های با پلن دیده می‌شوند» را می‌سازد.
- صدور فاکتور تمدید هم برای `Deactivated` رد می‌شد (`GetVisibleAccount` → «اکانت VPN پیدا نشد یا غیرفعال است!») — یعنی نمایش‌دادن اکانت در منو به‌تنهایی به تمدید نمی‌رسید.

## ۲. تصمیم‌ها

- **D1 — منو همه را فهرست می‌کند.** سوییچر هدر (و `get-user`/`full-info`) همهٔ اکانت‌های کاربرِ انتخابی را با هر وضعیتی برمی‌گردانند. مسیرهای sweep/threshold همچنان از مجموعهٔ «visible» (`GetVisibleBy*`) می‌خوانند — فقط لیست‌های رو‌به‌کاربر عوض شدند.
- **D2 — وضعیت پنجم «اتمام پلن» (مشتق).** نام را عملیات از میان گزینه‌ها انتخاب کرد. محاسبه: `HasPlan && (ExpirationDate ≤ now || TrafficLeft < 1 MB)` — همان predicate چرخهٔ رهاشدگی؛ محورهای NULL یعنی نامحدود و هرگز تمام‌نشدنی (`PlanStateBusiness.IsExhausted`). نمایش: جای «فعال» می‌نشیند وقتی status=`Active`؛ سه وضعیت ذخیره‌ای دیگر بج خودشان را می‌گیرند. در **هر دو** جا رندر می‌شود (منوی هدر + ردیف/کارت اکانت صفحهٔ مدیریت کاربران) — با یک helper مشترک (`accountStatusTitle`/`accountStatusColor`، منتقل‌شده از `management/users` به `@services`). **Amended by [Docs/50](50-sequential-renewal.md) phase 5 (2026-12-23):** the sequential timeline decides this state now — the `AccountEntitlement` join of the overview query answers `HasUsablePlan` (no usable current grant = «اتمام پلن») and the view test is only the fallback of a row that has not been materialized yet; `PlanStateBusiness.IsExhausted` stays for that fallback. A `queuedCount` rides the row (Docs/50 D3) and the switcher shows it as a muted +N badge.
- **D3 — احیا با تمدید (اصلاح Docs/22 D12).** `Deactivated` دیگر در مسیر تمدید «ترمینال» نیست: صدور فاکتور می‌پذیرد (`GetRenewableAccount`)، تسویه با حرکت CAS یعنی `SetStatusFrom([id], Deactivated→Active)` فعالش می‌کند و همان همگام‌سازی عادی دوباره روی سرور می‌سازدش. اکانتِ رهاشده (۴۰ روز) همیشه stale است پس انتخاب realm اجباری می‌ماند (همان جریان قبل)؛ اکانتِ تازه‌غیرفعال‌شده با فعالیت اخیر بدون تغییر realm در جای خودش احیا می‌شود. تاریخچهٔ موفقیت جملهٔ «و اکانت دوباره فعال شد» می‌گیرد. ردِ `Suspended` (D-A) و `Blocked` (بدهی، Docs/15 D11) دست‌نخورده ماند.
- **D4 — ناحیهٔ دسترسی.** `AccessService.RebuildTargetArea` با `GetByUsers` (همهٔ وضعیت‌ها) می‌سازد؛ `CheckAccountAccess` پس id اکانتِ `Deactivated` را می‌پذیرد — لایهٔ application همچنان عملیات سرویس (دانلود کانفیگ، تغییر پسورد VPN، …) را رویش رد می‌کند؛ فقط مسیرهای تمدید/plan-info بازند.
- **D5 — نمای محدود داشبورد.** ویجت‌های per-account فقط برای status=`Active` رندر و فراخوانی می‌شوند؛ انتخاب `Suspended`/`Blocked`/`Deactivated` نمای خالی + اطلاع وضعیت می‌گیرد (به‌جای toast خطا در هر endpoint — که برای `Suspended` از قبل اتفاق می‌افتاد). «اتمام پلن» (Active) ویجت‌ها را نگه می‌دارد: بج، حالت نمایشی است نه سرویسی.
- **D6 — انتخاب پیش‌فرض.** `UserService` در نبود انتخاب ذخیره‌شده، اولین ردیف غیر-`Deactivated` را برمی‌دارد؛ فهرستِ فقط-`Deactivated` همان یک ردیف را انتخاب می‌کند (نقطهٔ ورود احیا). فرم تمدید برای اکانت `Deactivated` جملهٔ راهنما نشان می‌دهد («این اکانت غیرفعال است؛ با تمدید دوباره فعال می‌شود.»).

## ۳. پیاده‌سازی

| قطعه | تغییر |
|---|---|
| `IVpnAccountRepository`/`VpnAccountRepository` | `GetByUsers(IEnumerable<int>)` (همهٔ وضعیت‌ها)؛ SQL ویو overview ستون `RealmTitle` گرفت |
| `PlanStateBusiness` | `IsExhausted(hasPlan, expiration, trafficLeft)` — یک predicate مشترک backend |
| مدل‌ها | `UserVpnAccountModel.PlanExhausted` (+ متد `Of(UserAccountOverviewModel)` — تنها mapper لیست‌ها)؛ `VpnAccountSummaryModel` حذف شد (هم‌شکل بود)؛ `UserAccountRowModel.PlanExhausted` |
| لیست‌ها | `AuthApplication.Login`، `AccountApplication.LoadVpnAccounts`، `VpnApplication.GetAccounts` — هر سه به یک کوئری `GetAccountsOverview([username])` + همان mapper؛ وابستگی `IRealmRepository` از هر سه برداشته شد (Dapper→Dapper، دو کوئری→یکی) |
| `UserManagementApplication.GetList` | نگاشت `PlanExhausted` روی ردیف اکانت |
| `AccessService` | `RebuildTargetArea` → `GetByUsers` (D4) |
| `PlanApplication` | `GetVisiblePlanAccount` → `GetAccount`؛ `GetRenewableAccount` → `Deactivated` مجاز؛ `RenewalCore` → CAS احیا داخل تراکنش، flip حافظه بعد از CAS (ترتیب مهم: moq همان entity است) |
| فرانت | `@services/message-handler/account-status.ts` (helper مشترک + حالت پنجم)؛ بج در منوی هدر (`default-header`) و ردیف/کارت اکانت؛ `UserService.defaultAccountId`/`hasOperableAccount`؛ گارد داشبورد و نمودار ترافیک؛ راهنمای فرم تمدید؛ متن `management.users.status.plan-finished` و `renewal.labels.revive-hint` |

**راحیِ سرور بعد از حذف:** sweep چهل‌روزه کاربر را از دیتاپلین پاک می‌کند (`RemoveUsers`). هر دو آداپتور واقعی upsert هستند: User Manager در `CheckUser` کاربرِ نبود را می‌سازد (`UserManagerHelper.GetUser` → `Save`) و x-ui در `SyncUserAndActive` با `GetClient == null` به `AddClient` می‌رود؛ RadiusDesk اصلاً پیاده نشده (`NotImplementedException`، Docs/14 L8). آداپتورهای mock همین رفتار را دارند.

## ۴. موارد عمداً دست‌نخورده

- رد تمدید برای `Suspended` (Docs/20 D-A) و `Blocked` (Docs/15) — فقط `Deactivated` احیا می‌شود.
- sweep/threshold از `GetVisibleBy*` می‌خوانند (معنای «visible» برای آن مسیرها همان ماند).
- `VpnApplication.GetActiveAccount` (traffic-data، کانفیگ، تغییر پسورد VPN) همچنان `GetVisibleAccount` — عملیات سرویس برای `Deactivated` رد می‌ماند.
- کاربر پنلِ غیرفعال اصلاً لاگین نمی‌شود — خارج از دامنه.

## ۵. اثر بر اسناد دیگر

- **Docs/22 D12**: جملهٔ «Deactivated is terminal» با D3 اینجا اصلاح شد — تمدید احیا می‌کند؛ سایر معانی (خودکار بعد از رهاشدگی، جدایی از وضعیت پنل) پابرجا.
- **Docs/08**: ردیف‌های `get-user` و `/api/vpn/accounts` به‌روز شدند (`planExhausted`، همهٔ وضعیت‌ها).
- **Docs/12**: وضعیت جاری.
- **Docs/18 §4**: ماتریس ردیف جدید گرفت (§۶).

## ۶. آزمون‌ها

| تست | می‌پوشاند |
|---|---|
| `RenewalRevivalTest.Settlement_RevivesADeactivatedAccount` | احیای مسیر stale: CAS با id درست، `MigrateUserRealm`، وضعیت نهایی `Active` |
| `RenewalRevivalTest.Settlement_NonStaleDeactivatedAccount_RevivesInPlace` | احیا در جای خود: `SyncUserAndActive` وضعیتِ فعال‌شده را می‌بیند |
| `PlanApplicationTest.Renewal_DeactivatedAccount_IsAcceptedAndGatedByTheStaleRealmRule` | صدور فاکتور برای `Deactivated` — گیت بعدی realm است نه وضعیت |
| `PlanApplicationTest.GetPlanInfo/GetPlanState_DeactivatedAccount_StillReads` | قرارداد جدید خواندن plan برای `Deactivated` |
| `VpnApplicationTest.GetAccounts_ListsDeactivatedAccountsAndMarksExhaustedPlans` | D1 + D2 روی endpoint |
| `AuthAppTest.CheckUserPassword_LoginCarriesDeactivatedAccountsWithTheExhaustedFlag` | همان روی payload لاگین |
| `Controller.AccessService.CheckAccountAccess_DeactivatedAccount_StaysReachable` | D4 |
| `LocalDatabase.AccountRepositoryTest` | `GetByUsers` همهٔ وضعیت‌ها را برمی‌گرداند (در برابر `GetVisibleByUsers`)؛ `RealmTitle` در SQL overview |
| فرانت: `default-header` (ردیف‌ها + بج‌ها)، `user-servcie` (اولویت انتخاب پیش‌فرض + `hasOperableAccount`)، `dashboard` (نمای محدود)، `renewal` (راهنمای احیا)، `user-account-row` (بج پنجم + حفظ بج ذخیره‌ای) | D1/D2/D5/D6 |

## ۷. باز

- هیچ. (نکتهٔ محیطی، ربطی به این تغییر ندارد: پنج تست OVPN-certificate موجود — `SendCertEmail`/`DownloadVpnConfig` — روی درخت پاک هم fail می‌شوند؛ شکست SshHandlerMoq محیط تست است.)
