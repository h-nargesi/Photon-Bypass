# ۲۷ — User Manager: کندی sync ساعتی و درخواست وضعیت اتصال

> **English summary**: Incident and decision record of 2026-11-29 for the `UserManager` data-plane on VM04. Two symptoms — `GET /api/connection/current-con-state` failing (400/500) or taking 35–60 s, and the hourly `JobInterval` spending ~75 s in `UpdateTrafficData` while holding the per-server API token — trace to (1) the User Manager session table (155k rows) that every filtered `print` scans server-side, (2) a sync window that reaches back to the oldest open session (7 days = 56k rows every hour), and (3) the per-server API token added in `4fbb31b`. Facts verified on the router: the API evaluates the ISO `T` date literal correctly while the console `where` needs a quoted space literal; User Manager keeps its usage counters separately from the session list (deleting a user's closed sessions leaves `user monitor` unchanged). Decisions: keep the API literal, delete closed sessions nightly on the router followed by `optimize-db`, and an ordered implementation plan for the next session. **No code changed in this session.**

**وضعیت:** ثبت تصمیم، ۲۰۲۶-۱۱-۲۹. همه‌ی اقلام اجرایی برای جلسه‌ی بعد هستند. این فایل handoff آن جلسه است.

---

## ۱. علائم و خط زمانی (2026-11-29)

| زمان | مشاهده در `events-20261129.log` |
|---|---|
| 13:23:07 → 16:02:56 | ۲۶ بار `System.FormatException: String '1h45m' was not recognized as a valid TimeSpan` → HTTP 500 روی `current-con-state` (accountهای 104، 105، 106، 23) |
| 13:22:06 | یک درخواست 61.6 ثانیه طول کشید (پشت خواندن job) |
| 14:26:10، 15:26:03، 17:04:51 | `UserException: Cannot reach the User Manager API (service port 8728) of server (1:VM04) through the tunnel within 15s` → HTTP 400؛ حدود 1.4 ثانیه بعد `JobInterval threw an unhandled Exception: System.IO.IOException: Can not read sentence from connection` |
| 19:03 (بیلد جدید + لاگ تشخیصی موقت) | job: `ConnectTo` 0.46 ثانیه، `LoadList` **74.2 ثانیه / 56,636 ردیف**. درخواست A: 38.0 ثانیه انتظار روی توکن + 9.6 ثانیه `LoadList` برای **۱ ردیف** = 48.0 ثانیه. درخواست B: 25.1 + 9.7 = 34.9 ثانیه |

دو خطای اول با commit `4fbb31b` (`fix(radius): keep one User Manager API connection per server`) رفع شدند: توکن per-server در `SessionRadiusSyncUserManagerService` و `TikTimeHelper.FromTikTimeToTimeSpan` به‌جای `TimeSpan.Parse`. بیلدی که خطای 17:04 را داد **قبل از** آن commit بود: stack trace به `SessionRadiusSyncUserManagerService.cs:line 25` و `89` اشاره می‌کند (بعد از commit خطوط 34 و 101 است) و `Publish/Portal/*.dll` ساعت 15:57 ساخته شده بود.

خطای 400 در build قدیمی این‌طور بود: درخواست dashboard در حین خواندن job اتصال دوم tik4net را روی همان port-forward باز می‌کرد؛ اتصال دوم stall می‌شد، بعد از 15 ثانیه (`Tik4NetOpenTimeoutSeconds`) تانل drop می‌شد و خواندن job هم می‌مرد. هر سه بار دقیقاً در پنجره‌ی `JobInterval` بود (startup یا مرز ساعتی).

---

## ۲. ریشه‌ها

| # | ریشه | محل |
|---|---|---|
| R1 | **پنجره‌ی sync به قدیمی‌ترین session باز برمی‌گردد.** `TrafficDataRepository.LastUpdateTime` مقدار `isnull(MinOpenStart, LastStart)` را برمی‌گرداند. `shahrokhm-45` از `2026-11-22 13:01:42` واقعاً وصل است (interim update می‌رسد، 41.7GiB)؛ پس پنجره ۷ روز و هر ساعت ۵۶ هزار ردیف است. هر session دیرپای دیگری پنجره را بزرگ‌تر می‌کند. | `Infrastructure/Repository/TrafficDataRepository.cs:65`، `ServerManagementService.UpdateTrafficData` |
| R2 | **هر `print` با فیلتر روی جدول session یک scan کامل سمت روتر است.** `GetActiveConnections` با `?user=… ?active=yes` برای ۱ ردیف 9.6 ثانیه طول می‌کشد؛ `ConnectTo` فقط 0.18 ثانیه است. یعنی هر بار dashboard حدود ۱۰ ثانیه CPU روتر. | `SessionRadiusSyncUserManagerService.GetActiveConnections` |
| R3 | **توکن per-server درخواست dashboard را پشت job صف می‌کند.** این رفتار مورد انتظار `4fbb31b` است (به‌جای kill تانل)، ولی `GetToken` سقف زمانی ندارد و هیچ کشی نیست. فرانت‌اند هم برای هر اکانت جدا این درخواست را می‌زند و آن‌ها روی توکن پشت هم می‌افتند (17 تا 29 ثانیه در 14:58). | `ServerBridge/ResourceSynchronization.cs` |
| R4 | **هزینه‌ی انتقال/parse در job.** 56,636 ردیف در 74.2 ثانیه = 1.3ms به‌ازای هر ردیف. حدس: `ApiConnection.ReadWord` پاسخ را بایت‌به‌بایت می‌خواند (`ReadByte()`، خطوط 254 تا 323)؛ حدود ۱۴ میلیون `recv` تک‌بایتی. **آزمایش‌نشده.** | `Tik4net/tik4net/Api/ApiConnection.cs` |
| R5 | **سوراخ‌های اطراف:** `AccountRadiusSyncUserManagerService.ChangeVpnPassword` توکن ندارد؛ `JobInterval` بدون `StartAt` است و همان لحظه‌ی start اجرا می‌شود؛ دور `UpdateTrafficData` try/catch نیست؛ `SweepDeactivateUsers` هر ساعت `LoadAll<UserModel>` می‌کند؛ sweep روی x-ui در 13:23:11 حدود ۲۵ `updateClient` پشت سر هم زد. | `MikrotikRadius/Application/AccountRadiusSyncUserManagerService.cs:175`، `Application/Management/JobInterval.cs` |

---

## ۳. اندازه‌گیری‌ها (روتر VM04، RouterOS 7.21.4)

| اندازه | مقدار | نتیجه |
|---|---|---|
| کل sessionها (19:50) | 155,077 | حدود ۱۹ روز تاریخچه؛ میانگین ۸ هزار در روز |
| `started>"2026-11-22 13:01:41"` (19:58) | 59,715 | همان پنجره‌ی ۷ روزه‌ی job + رشد |
| `started>"2026-11-29 07:01:41"` | 6,307 | اوج شبانه حدود ۳٬۴۰۰ در ساعت |
| job در 19:04 | 56,636 | 59,715 − 56,636 = 3,079 در ۵۴ دقیقه؛ **فیلتر API کار می‌کند** |
| scan سمت روتر | ≈62µs به‌ازای هر ردیف | 9.6s ÷ 155 هزار |
| انتقال + parse در job | ≈1.3ms به‌ازای هر ردیف | 74.2s ÷ 56,636 |

---

## ۴. یافته‌های RouterOS

**F1 — فرمت literal تاریخ در API و کنسول فرق دارد.**

| مسیر | عبارت | نتیجه |
|---|---|---|
| API (tik4net) | `?>started=2026-11-22T13:01:41` | درست (۵۶ هزار از ۱۵۵ هزار) |
| کنسول، بدون quote | `where started>2026-11-22T13:01:41` | **همه‌ی ردیف‌ها** (155,079)؛ با `<` صفر |
| کنسول، quote + فاصله | `where started>"2026-11-29 07:01:41"` | درست |

در کنسول literal بدون quote از نوع string تشخیص داده می‌شود و مقایسه‌ی time با string بر اساس رتبه‌ی نوع انجام می‌شود، نه مقدار. در اسکریپت‌های روتر از متغیر time-typed (مثل `[/system clock get date] - 2d`) یا quoted استفاده کنید.

**F2 — User Manager آمار مصرف را جدا از لیست session نگه می‌دارد.** آزمایش روی VM04: `user monitor shahrokhm` قبل و بعد از حذف همه‌ی sessionهای بسته‌ی او یکسان بود (`total-uptime 5w1d15h47m55s`، `total-download 152.8GiB`، `total-upload 21.8GiB`). مستند MikroTik هم همین را می‌گوید: `user monitor` آمار تجمعی نشان می‌دهد، `router reset-counters` «Clear all statistics» است، `reset-counters-interval` «all associated user statistics are cleared» را صفر می‌کند، و مهاجرت v6→v7 `user-counters` و `sessions` را جدا import می‌کند. limitationها با accounting و interim update اعمال می‌شوند.

**F3 — ۸ session فعال در 19:42؛ قدیمی‌ترین `shahrokhm-45` از 2026-11-22 13:01:42.** session واقعی و وصل است، نه stale.

**F4 — پنل به جدول session روتر وابسته نیست.** منبع حقیقت مصرف `TrafficData` محلی است؛ `Merge` فقط ردیف‌هایی را به‌روز یا درج می‌کند که روتر برمی‌گرداند و به ردیف محلیِ غایب دست نمی‌زند. نمودار ۳۰ روزه، `TotalPlanState` و ظرفیت همه محلی‌اند.

---

## ۵. تصمیمات

| # | تصمیم | وضعیت |
|---|---|---|
| D1 | **فرمت literal در API همان `ToString("s")` با `T` می‌ماند.** عوض‌کردن آن به فرمت کنسول ریسک دارد (اگر پارسر API quote را بخشی از مقدار بداند، همه‌ی ۱۵۵ هزار ردیف برمی‌گردد). قاعده‌ی فاصله فقط برای کنسول است. | تأییدشده با اندازه‌گیری |
| D2 | **حذف شبانه‌ی sessionهای بسته روی VM04 و بعد از آن `optimize-db`.** فقط `active=no`؛ فقط `ended` قدیمی‌تر از cutoff؛ هرگز session فعال؛ اجرا خارج از اوج. cutoff پیشنهادی **۴۸ ساعت** (باید تأیید شود). | تصمیم کاربر؛ اجرا در جلسه‌ی بعد |
| D3 | مابقی اقلام در جلسه‌ی بعد پیاده‌سازی می‌شود. در این جلسه کد تغییر نکرد و لاگ‌های تشخیصی موقت از working tree حذف شدند. | تصمیم کاربر |

اقلام پیشنهادی برای اجرا (اولویت‌بندی‌شده در §۶): توکن برای `ChangeVpnPassword`؛ تأخیر اولیه و try/catch در `JobInterval`؛ سقف انتظار در `GetToken` + کش کوتاه برای `GetActiveConnections`؛ تغییر کوئری sync به `active=yes` + `ended > watermark`؛ آزمایش `BufferedStream`؛ تست pin برای فرمت literal.

---

## ۶. طرح اجرا (جلسه‌ی بعد، به ترتیب)

### گام ۱ — حذف شبانه روی روتر (D2؛ بدون کد)

اجرا روی VM04 با `/system scheduler` + `/system script`. مستقل از پنل است و به تانل وابسته نیست. پیش‌نویس (روی روتر باید تأیید شود):

```
/system script add name=um-session-cleanup policy=read,write,policy,test source={
  :local cutoff ([/system clock get date] - 2d)
  :local before [/user-manager/session print count-only where active=no && ended < $cutoff]
  /user-manager/session remove [find where active=no && ended < $cutoff]
  /user-manager/database/optimize-db
  :log warning ("um-session-cleanup: removed " . $before . " closed sessions ended before " . $cutoff)
}
/system scheduler add name=um-session-cleanup start-time=04:00:00 interval=1d on-event="/system script run um-session-cleanup"
```

policyهای اسکریپت و scheduler را روی روتر تنظیم کنید (`remove` و `optimize-db` به `write` نیاز دارند).

ترتیب اولین اجرا:

1. backup: `/user-manager/database/save <name>`
2. فقط `count-only` با همان شرط؛ عدد را با انتظار مقایسه کنید (حدود ۱۵۰ هزار برای بار اول).
3. اجرای دستوری اسکریپت در ساعت کم‌بار.
4. تأیید: `/user-manager/session print count-only` (انتظار ۲۰ تا ۲۵ هزار) و `user monitor` دو سه کاربر قبل/بعد.

اثر تخمینی با retention ۴۸ ساعت: جدول ۲۰ تا ۲۵ هزار ردیف؛ dashboard حدود 1.4 ثانیه؛ job حدود ۳۰ ثانیه (پنجره فقط همان دو روز را برمی‌گرداند). پنجره‌ی R1 با این گام کوچک می‌شود ولی از بین نمی‌رود؛ برای ثانیه‌ای‌شدن job گام ۳ (و در انتقال، گام ۴) لازم است.

جایگزین: job ساعت ۴ در پنل با کانال دستور SSH (`ISshHandler.ConnectTo(server)` و `Execute`). وابسته به بالا بودن پنل و تانل است؛ فقط اگر شرط «آخرین sync موفق» لازم باشد انتخاب شود.

### گام ۲ — تغییرات کوچک و کم‌ریسک

1. `AccountRadiusSyncUserManagerService.ChangeVpnPassword`: `using var token = await synchronization.GetToken(radius.Name);` قبل از `ConnectTo` (همان الگوی بقیه‌ی متدها) + تست هم‌شکل `SessionRadiusSyncUserManagerServiceTest`.
2. `JobInterval`: `StartAt` با تأخیر چند دقیقه بعد از start (پنجره‌ی بلاک بعد از هر deploy/publish برود) + try/catch دور `UpdateTrafficData` با لاگ خطا و ادامه‌ی job + به‌روزرسانی `JobIntervalTest`.
3. `ResourceSynchronization.GetToken(name, timeout)`: بعد از سقف (مثلاً ۳ تا ۵ ثانیه) `UserException` «بعداً تلاش کنید»؛ کش ۱۵ تا ۳۰ ثانیه‌ای per `(realm, username)` برای `GetActiveConnections`؛ فرانت‌اند درخواست‌های موازی per-account را کم کند یا به کش تکیا کند.

### گام ۳ — پنجره‌ی sync (billing-critical؛ اول طراحی، بعد کد)

جایگزینی پنجره‌ی `started > MinOpenStart` با دو کوئری روی همان اتصال:

- `?active=yes` — همه‌ی sessionهای باز (refresh counters زنده)
- `?>ended=<watermark>` — هر sessionی که بعد از watermark بسته شده (counters نهایی)، مستقل از زمان شروع

پوشش: new+closed در کوئری دوم، open در کوئری اول، previously-open-now-closed در کوئری دوم. watermark فقط بعد از `Save` موفق جلو می‌رود (crash-safe). هر کوئری یک scan سمت روتر است (با جدول ۲۰ هزار ردیف ≈1.3 ثانیه).

جای‌های تغییر: `SessionRadiusSyncUserManagerService.GetTrafficData`، `TrafficDataRepository.LastUpdateTime`، `ServerManagementService.UpdateTrafficData`، رفتار فیلتر در `Tik4NetHandlerMoq`، تست‌های `SessionRadiusTest.GetTrafficData_*` و `ServerManagementServiceTest.UpdateTrafficData*`، و ردیف‌های مربوط در Docs/18.

### گام ۴ — آزمایش `BufferedStream` (R4)

در `ApiConnection.Open/OpenAsync` مسیر non-SSL: `_tcpConnectionStream = new BufferedStream(tcpStream, 64 * 1024)`. `BufferedStream` قبل از read بافر write را flush می‌کند؛ پروتکل request/response است. اثرش را با همان نقاط timing موقت اندازه بگیرید (job `LoadList` با همان تعداد ردیف). فقط اگر کاهش محسوس بود نگه داشته شود.

### گام ۵ — تست pin برای D1

تستی که `GetTrafficData(server, index)` را صدا می‌زند و روی mock، پارامتر `>started` با مقدار `index.AddSeconds(-1).ToString("s")` را assert می‌کند؛ تا کسی فرمت API را به فرمت کنسول «اصلاح» نکند. ردیف Docs/18 هم‌زمان.

### گام ۶ — اختیاری/بعداً

- منبع dashboard: `/ppp active` روی NAS با `MikrotikDirectService.GetActivePppConnections` (جدول کوچک) به‌جای sessionهای UM.
- throttle برای burst نرمایشی `updateClient` روی x-ui (Docs/16 D3: هر update ممکن است Xray را restart کند).
- `VlessLinkService.GetVlessLink` دو بار `GET xui/API/inbounds/` می‌زند (کل clientها) برای هر `config-info`/`download`.
- مسیر OpenVPN (`MikrotikDirectService.GetOVpnCertificate`): `export-certificate` و چندبار خواندن file برای هر دانلود.

---

## ۷. پذیرش بعد از اجرا

- بیرون از پنجره‌ی job: `Request finished ... current-con-state` بدون 400/500 و در حدود چند ثانیه.
- `count=` در `LoadList` job از مرتبه‌ی پنجره‌ی retention (بعد از گام ۳: صدها ردیف).
- هیچ `ssh-tunnel disconnected ... reason=User Manager API open timeout` و هیچ `JobInterval threw`.
- روی روتر: `/user-manager/session print count-only` در بازه‌ی مورد انتظار و `user monitor` بدون تغییر بعد از cleanup.

---

## ۸. مسیرهای اشتباه این جلسه (تکرار نشوند)

- **«تأخیر به‌ازای هر word از داخل تانل»** رد شد: `ConnectTo` فقط 0.18 ثانیه است؛ ۹٫۶ ثانیه‌ی درخواست scan سمت روتر است.
- **«فیلتر تاریخ کار نمی‌کند و همه را برمی‌گرداند»** فقط در کنسول درست است؛ در API با همان literal `T` پنجره درست برمی‌گردد (§۳).
- **stack trace خطوط 25/89** یعنی build قبل از `4fbb31b`؛ بعد از آن 34/101. هنگام مقایسه‌ی لاگ و سورس به این توجه شود.
