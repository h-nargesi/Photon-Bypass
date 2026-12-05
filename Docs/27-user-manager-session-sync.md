# ۲۷ — User Manager: کندی sync ساعتی و درخواست وضعیت اتصال

> **English summary**: Incident and decision record of 2026-11-29 for the `UserManager` data-plane on VM04. Two symptoms — `GET /api/connection/current-con-state` failing (400/500) or taking 35–60 s, and the hourly `JobInterval` spending ~75 s in `UpdateTrafficData` while holding the per-server API token — trace to (1) the User Manager session table (155k rows) that every filtered `print` scans server-side, (2) a sync window that reaches back to the oldest open session (7 days = 56k rows every hour), and (3) the per-server API token added in `4fbb31b`. Facts verified on the router: the API evaluates the ISO `T` date literal correctly while the console `where` needs a quoted space literal; User Manager keeps its usage counters separately from the session list (deleting a user's closed sessions leaves `user monitor` unchanged). Decisions: keep the API literal, delete closed sessions nightly on the router followed by `optimize-db`, and an ordered implementation plan for the next session. **No production code changed in this record.**
>
> **Second session (2026-11-29, §9–§10) — measured, not assumed.** Three VM-tier probes on `Mikrotik-Base` (RouterOS 7.20.6) with a fake RADIUS NAS (`FakeNas`, test code only). **A:** User Manager builds a session from an Accounting-Start alone — no Access-Request needed — so the fake NAS is viable and the PPP client is no longer a prerequisite for session tests; `download` = `Acct-Output-Octets`, `upload` = `Acct-Input-Octets`; closed rows stay in the table. Two RouterOS rules are built into the client: an Accounting-Request that carries a `Message-Authenticator` is dropped silently, an Access-Request without one is. **B** (10,000 closed + 8 open rows): the cleanup script of §6 step 1 works as drafted — typed cutoff, 10,000 rows removed in 3.8 s, `optimize-db` negligible, `user monitor` unchanged (F2 confirmed on the test VM); `?active=yes` in the API agrees with the console and costs one scan (~0.2 s for 10k rows); **but on 7.20.6 no date literal selects anything in the API `>`/`<` filter (`?>ended=`/`?>started=` → 0 rows) while the console's quoted space literal and `[:totime "..."]` select exactly the right rows** — the opposite of what VM04 (7.21.4) shows for the API. D1 therefore holds on VM04 but is version-dependent: re-check it read-only on VM04 before step 3 relies on an API date filter, and bring the test VM to the production RouterOS version. **C** (tunnel capacity, Docs/27 §1): the stall of a second API connection during a bulk read does **not** reproduce on the test VM — not on the pooled forward, a second forward of the same SSH.NET session, a second session, or through OpenSSH, with the second connection 0.3 s or 10 s into a 31 s read; it always gets through (open ≤ 4.5 s, reply ≤ 9.2 s, first read unchanged). What remains open is VM04-specific.
>
> **Third session (2026-11-30, §11) — code.** Reads keep the per-server token: the dashboard waits at most 5 seconds, the hourly traffic read waits without that cap, and mutations take no token. `JobInterval` starts 5 minutes after process start, and a failed `UpdateTrafficData` no longer aborts the rest of the hour. A mock test pins the API date literal. Still open: the `GetActiveConnections` cache, and the `active=yes` + `ended > watermark` window.
>
> **Fourth session (2026-11-30, §6 step 1) — router scheduler armed; first run verified 2026-12-01.** On `Mikrotik-Base` (7.20.6) an interactive shell asks `Optimize database? … [y/N]` and `n` cancels, while `/system script run` does not ask and a vacuum after deleting 600 closed rows shrank `db-size` 242416 → 185072 and `um5.sqlite` 118784 → 61440. On VM04 (7.21.4, clock `Asia/Tehran`) the same script plus a scheduler was installed: `next-run=2026-12-01 04:00:00`, `run-count=0`. Read-only counts at 12:36: 160516 sessions, 46 active, 138007 closed and ended before `date - 2d`. Backup `um-before-cleanup-20261130.umb` taken first. **The first run is verified — read-only on 2026-12-01 (§6 step 1; record on the infrastructure side):** it ran on time at 04:00:00 (`run-count=1`, `next-run=2026-12-02 04:00:00`, no reboot since install), the table went 160516 → 23389 rows (42 active, 46 before) with nothing older than the cutoff left, the cut is on `ended` only (a session started 2026-11-22 that ended 2026-12-01 11:01 stayed), active rows and user counters are intact, and the main SQLite file was rebuilt to 3.8MiB — the deletion and the vacuum on 7.21.4 are both observed. Two limits found: the script's `:log warning` summary line is unrecoverable (memory log only, ~1000 lines with quarter-of-an-hour churn, no disk log — future checks compare row counts, not the log), and `db-size` is the main file plus a write-ahead log that regrows to ~22MiB between runs (~9k rows a day), so only the main-file size shows the vacuum. The installed form (three differences from the draft), the read-only counts, the backup's rollback scope, and the three-user `user monitor` baseline for the after-check are in §6 step 1; the full command record is kept on the infrastructure side (Docs/23 D2).

**وضعیت:** ثبت تصمیم، ۲۰۲۶-۱۱-۲۹. **جلسه‌ی دوم (۲۰۲۶-۱۱-۲۹، عصر):** سه probe روی `Mikrotik-Base` اجرا شد (§۹ و §۱۰)؛ فقط کد تست و مستندات تغییر کرد. **جلسه‌ی سوم (۲۰۲۶-۱۱-۳۰):** سقف توکن خواندن، جدابودن اعمال تغییر از توکن، تأخیر و try/catch در `JobInterval`، و تست pin فرمت literal در کد نشست (§۱۱). **جلسه‌ی چهارم (۲۰۲۶-۱۱-۳۰، ظهر):** پاک‌سازی شبانه روی VM04 مسلح شد — scheduler `um-session-cleanup`، `next-run=2026-12-01 04:00:00`، `run-count=0`؛ cutoff همان `date - 2d`. **اولین اجرا ۲۰۲۶-۱۲-۰۱ ۰۴:۰۰ رخ داد و همان روز فقط-خواندنی تأیید شد (§۶ گام ۱):** ۱۶۰۵۱۶ → ۲۳۳۸۹ سشن، هیچ ردیف قدیمی‌تر از cutoff نماند، ردیف‌های فعال و شمارنده‌ها سالم، فایل اصلی SQLite به 3.8MiB rebuild شد — حذف و vacuum روی 7.21.4 هر دو دیده شدند. کش `GetActiveConnections` و پنجرهٔ `active=yes` + `ended > watermark` هنوز بازند.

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

**F5 — فیلتر تاریخ در API به نسخه‌ی RouterOS بستگی دارد (§۹.۲؛ ۲۰۲۶-۱۱-۲۹، `Mikrotik-Base`، 7.20.6).** روی 7.20.6 **هیچ** literal تاریخ/زمانی در فیلتر `>`/`<`‌ی API ردیفی برنمی‌گرداند: `?>ended=2026-11-29T20:30:27` و `?>started=…` صفر ردیف، با فرمت فاصله‌دار و فقط-تاریخ هم صفر؛ `?ended=2026-11-29 20:30:27` (برابری) کار می‌کند. همان مقایسه در کنسول با quote درست است: `ended>"2026-11-29 20:30:27"` → 7,490 ردیف (دقیقاً ردیف‌های بعد از watermark) و `ended>[:totime "…"]` هم 7,490. VM04 (7.21.4) برعکس است (§۳): همان literal `T` در API ۵۶ هزار ردیف برگرداند. پس D1 روی VM04 درست است ولی قابل تعمیم به هر روتر نیست: پیش از گام ۳ روی VM04 فقط‌خواندنی بازبینی شود، و VM تست به نسخه‌ی RouterOS تولید ارتقا یابد تا لایه‌ی VM همان رفتار را ببیند.

**F6 — `[/system clock get date]` روی 7.20.6 از نوع `str` است** (`:put [:typeof [/system clock get date]]` → `str`). `date - 2d` و `date + 1d` time-typed می‌شوند (`2969w1d00:00:00` = نیمه‌شب دو روز قبل). شرط پیش‌نویس اسکریپت پاک‌سازی (`ended < $cutoff` با `cutoff = date - 2d`) درست کار می‌کند؛ ولی `[/system clock get date]` تنها (string) هیچ ردیفی را انتخاب نمی‌کند، چون فیلد time با string بر اساس رتبه‌ی نوع مقایسه می‌شود.

---

## ۵. تصمیمات

| # | تصمیم | وضعیت |
|---|---|---|
| D1 | **فرمت literal در API همان `ToString("s")` با `T` می‌ماند.** عوض‌کردن آن به فرمت کنسول ریسک دارد (اگر پارسر API quote را بخشی از مقدار بداند، همه‌ی ۱۵۵ هزار ردیف برمی‌گردد). قاعده‌ی فاصله فقط برای کنسول است. | تأییدشده با اندازه‌گیری روی VM04 (7.21.4). **روی 7.20.6 فیلتر تاریخ API هیچ ردیفی برنمی‌گرداند (F5)** — پیش از گام ۳ روی VM04 بازبینی شود |
| D2 | **حذف شبانه‌ی sessionهای بسته روی VM04 و بعد از آن `optimize-db`.** فقط `active=no`؛ فقط `ended` قدیمی‌تر از cutoff؛ هرگز session فعال؛ اجرا خارج از اوج. cutoff **۴۸ ساعت** (`date - 2d`). سؤال `[y/N]` فقط در ترمینال تعاملی است؛ داخل `/system script run` روی 7.20.6 پرسیده نشد و `db-size` واقعاً کم شد. روی VM04 (7.21.4) اولین اجرا vacuum را هم انجام داد — فایل اصلی SQLite به 3.8MiB rebuild شد (§۶ گام ۱)؛ خط لاگ اسکریپت بازیابی‌ناپذیر است (memory-log، بدون disk-log) و `db-size` = فایل اصلی + WAL. | اجرای اول ۲۰۲۶-۱۲-۰۱ ۰۴:۰۰ همان روز فقط-خواندنی تأیید شد: ۱۶۰۵۱۶ → ۲۳۳۸۹ ردیف، فقط `ended` قدیمی حذف شد، ردیف فعال و شمارنده‌ها سالم، فایل اصلی rebuild شد |
| D3 | مابقی اقلام در جلسه‌ی بعد پیاده‌سازی می‌شود. در جلسه‌ی ثبت تصمیم کد تغییر نکرد و لاگ‌های تشخیصی موقت از working tree حذف شدند. | تصمیم کاربر؛ بخشی در ۲۰۲۶-۱۱-۳۰ اجرا شد (§۱۱) |
| D4 | **توکن فقط برای خواندن.** `GetActiveConnections` حداکثر ۵ ثانیه منتظر توکن می‌ماند و بعد `UserException` «چند ثانیه بعد دوباره تلاش کنید.» می‌دهد. `GetTrafficData` همان توکن را بدون سقف کوتاه می‌گیرد. اعمال تغییر (رمز، فعال‌سازی، حذف، sweep، بستن session) توکن نمی‌گیرد؛ `ChangeVpnPassword` هم توکن نمی‌گیرد. | تصمیم کاربر، ۲۰۲۶-۱۱-۳۰، بر اساس probe C (§۱۰)؛ اجرا شد (§۱۱) |

اقلام پیشنهادی برای اجرا (اولویت‌بندی‌شده در §۶): توکن برای `ChangeVpnPassword`؛ تأخیر اولیه و try/catch در `JobInterval`؛ سقف انتظار در `GetToken` + کش کوتاه برای `GetActiveConnections`؛ تغییر کوئری sync به `active=yes` + `ended > watermark`؛ آزمایش `BufferedStream`؛ تست pin برای فرمت literal.

---

## ۶. طرح اجرا (جلسه‌ی بعد، به ترتیب)

### گام ۱ — حذف شبانه روی روتر (D2؛ بدون کد) — نصب شد ۲۰۲۶-۱۱-۳۰؛ اولین اجرا ۲۰۲۶-۱۲-۰۱ ۰۴:۰۰ همان روز فقط-خواندنی تأیید شد

اجرا روی VM04 با `/system scheduler` + `/system script`. مستقل از پنل است و به تانل وابسته نیست. پیش‌نویس جلسه‌ی اول — شکل نصب‌شده روی VM04 با سه تفاوت در «اجرا روی VM04» پایین آمده است:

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

**تمرین روی VM تست (۲۰۲۶-۱۱-۲۹، §۹.۲):** همین بدنه با `([/system clock get date] + 1d)` به‌جای cutoff همه‌ی ۱۰ هزار ردیف بسته را برداشت (`remove` ۳٫۸ ثانیه، `optimize-db` ۰٫۰۰۱ ثانیه، کل `run` ۵٫۵ ثانیه)، ۸ session باز دست‌نخورده ماند و `user monitor` قبل و بعد یکسان بود (F2). عبارت واقعی `([/system clock get date] - 2d)` بدون خطا اجرا شد و صفر ردیف برداشت. بازبینی فقط‌خواندنی `count-only` روی VM04 در ۲۰۲۶-۱۱-۳۰ انجام شد (اجرا روی VM04، پایین).

ترتیب پیش‌بینی‌شده‌ی اولین اجرا و وضعیت هر گام:

| # | گام | وضعیت (۲۰۲۶-۱۱-۳۰؛ اجرای اول ۲۰۲۶-۱۲-۰۱ تأیید شد) |
|---|---|---|
| ۱ | backup: `/user-manager/database/save <name>` | انجام شد، ۱۲:۳۹ — `um-before-cleanup-20261130.umb` |
| ۲ | فقط `count-only` با همان شرط؛ انتظار حدود ۱۵۰ هزار | انجام شد، ۱۲:۳۶ — **۱۳۸٬۰۰۷** ردیف (کمتر از انتظار؛ ≈۲۲٬۵۰۰ ردیف می‌ماند) |
| ۳ | اجرای دستوری اسکریپت در ساعت کم‌بار | **جایگزین شد** با scheduler روزانه؛ اجرای دستوری انجام نشد. اولین اجرا ۲۰۲۶-۱۲-۰۱ ۰۴:۰۰ به ساعت روتر — رخ داد و تأیید شد (پایین) |
| ۴ | تأیید: `count-only` (انتظار ۲۰ تا ۲۵ هزار) و `user monitor` دو سه کاربر قبل/بعد | انجام شد، ۲۰۲۶-۱۲-۰۱ فقط-خواندنی: `23389` ردیف (`active=yes` = ۴۲) و `user monitor` سه کاربر جدول پایین بدون افت — فقط رشد طبیعی (پایین) |

**اجرا روی VM04 (۲۰۲۶-۱۱-۳۰، ۱۲:۳۶ تا ۱۲:۴۰ +0330) — نصب شد؛ اولین اجرا ۲۰۲۶-۱۲-۰۱ ۰۴:۰۰ همان روز فقط-خواندنی تأیید شد (بلوک پایین).**

**English summary:** Installed on VM04 (7.21.4, clock `Asia/Tehran`) on 2026-11-30 between 12:36 and 12:40 +0330 — read-only steps first, backup second, install last. Script `um-session-cleanup` (`policy=read,write,test`) and the scheduler of the same name (`start-date=2026-12-01 start-time=04:00:00 interval=1d`) are enabled with `run-count=0`; the first run is 2026-12-01 04:00:00 router time, and nothing has been deleted yet. At 12:36 the table held 160516 sessions, 46 active and 138007 closed and ended before `date - 2d`, so about 22.5k rows would remain — inside the 20–25k estimate; `db-size` was 33.7MiB. Backup `um-before-cleanup-20261130.umb` (4062.5KiB) was taken first; loading it rolls the whole User Manager back to 12:39, so it is a short-term rollback point only. `user monitor … once` baselines for three users were recorded at 12:37 for the after-check. The installed form differs from the draft in three points: the policy typo is fixed, the script logs `db-size` before and after `optimize-db`, and the scheduler carries `start-date` and `policy`. The panel's hourly traffic read near 04:00 may fail once while the job holds the database; the 05:00 read covers the same window.

**شکل نصب‌شده — سه تفاوت با پیش‌نویس بالا:**

1. policy اسکریپت `read,write,test` است (`/system script add name=um-session-cleanup policy=read,write,test`)؛ `policy=read,write,policy,test` پیش‌نویس اشتباه تایپی بود.
2. اسکریپت `db-size` را قبل و بعد از `optimize-db` ثبت و در همان خط لاگ می‌آورد. بدنه: `cutoff = [/system clock get date] - 2d`؛ شمارش `active=no && ended < $cutoff`؛ ثبت `db-size`؛ `remove` همان ردیف‌ها؛ `/user-manager/database/optimize-db`؛ ثبت دوباره‌ی `db-size`؛ `:log warning` با پیشوند `um-session-cleanup: removed …` و تعداد حذف‌شده. منبع از یک فایل `.rsc` ایمپورت شد (`Script file loaded and executed successfully`) و آن فایل از روتر حذف شد؛ متن نصب‌شده را با `/system script print where name=um-session-cleanup` بخوانید.
3. scheduler `start-date` و `policy` دارد:

```
/system scheduler add name=um-session-cleanup start-date=2026-12-01 start-time=04:00:00 interval=1d on-event="/system script run um-session-cleanup" policy=read,write,test
```

**`optimize-db` روی VM تست، همان روز (7.20.6، ۶۰۰ ردیف probe):** در shell تعاملی `Optimize database? This can take a while depending on database size [y/N]:` پرسیده می‌شود و `n` جواب `action cancelled` می‌گیرد؛ همان دستور داخل `/system script run` بدون پرسش اجرا شد (پاسخ `Database optimized successfully`، `optimize-db=00:00:00.005756729`) و `db-size` از 242416 به 185072 بایت و `um5.sqlite` از 118784 به 61440 بایت رسید. probeها پاک شدند و User Manager روی VM تست به `enabled: no` برگشت. VM04 نسخه‌ی 7.21.4 است؛ این نتیجه‌ی 7.20.6 است و اولین اجرای VM04 نشان می‌دهد vacuum آنجا هم از اسکریپت انجام می‌شود یا نه.

**اندازه‌گیری‌های فقط‌خواندنی روی VM04 (۱۲:۳۶، قبل از backup؛ exit `0`):**

| اندازه | مقدار |
|---|---|
| ساعت روتر | `Asia/Tehran`، `gmt-offset: +03:30`، `12:36:18` `2026-11-30` |
| `[:typeof ([/system clock get date] - 2d)]` | `time`؛ مقدار `2969w2d00:00:00` (عبارت cutoff روی 7.21.4 هم time-typed است — F6) |
| کل sessionها | `160516` |
| `active=yes` | `46` |
| `active=no && ended < ([/system clock get date] - 2d)` | `138007` |
| باقی‌مانده بعد از اولین اجرا | ≈۲۲٬۵۰۰ (۱۶۰٬۵۱۶ − ۱۳۸٬۰۰۷) — داخل بازه‌ی ۲۰ تا ۲۵ هزار |
| `db-size` (User Manager) | `33.7MiB` |
| دیسک آزاد | `1916.4MiB` از `1998.1MiB` |
| `/ppp active` | `49` |
| RouterOS | `7.21.4` |

قدیمی‌ترین session فعال همان `shahrokhm-45` با `started=2026-11-22 13:01:42` است و هنوز به‌روز می‌شود (R1، F3). کاندید حذف نه خالی است نه کل جدول؛ sessionهای بسته‌شده در ۴۸ ساعت اخیر در فیلتر نیستند.

**خط پایه‌ی `user monitor` (۱۲:۳۷؛ `/user-manager/user monitor [find where name=<user>] once`) — مجموع‌های مصرف برای مقایسه‌ی بعد از اجرا؛ نباید کم شوند (F2):**

| کاربر | uptime | download | upload | active-sessions |
|---|---|---|---|---|
| `shahrokhm-45` | `15w3d10h24m34s` | `773.3GiB` | `67.6GiB` | `1` |
| `hamedna` | `36w1d20h48m5s` | `215.4GiB` | `20.0GiB` | `1` |
| `us-sohrab` | `18w3d16h32m9s` | `454.0GiB` | `29.8GiB` | `1` |

**backup (۱۲:۳۹):** `/user-manager/database/save name=um-before-cleanup-20261130` → `Database backup saved`؛ روی روتر `um-before-cleanup-20261130.umb` (`4062.5KiB`، `2026-11-30 12:39:15`) و یک کپی محلی (`4160047` بایت) بیرون از git — فایل اطلاعات کاربران را دارد. **محدودیت:** `load` این فایل کل User Manager را به ۱۲:۳۹ برمی‌گرداند، از جمله تغییر بعدی کاربران و counterها؛ پس فقط rollback point کوتاه‌مدت است.

**نتیجه‌ی نصب (۱۲:۴۰):** `/system scheduler print detail where name=um-session-cleanup` → `start-date=2026-12-01 start-time=04:00:00 interval=1d run-count=0 next-run=2026-12-01 04:00:00`، بدون `X` (فعال)؛ شمارش sessionها `160550` — بیشتر از `160516`، یعنی رشد، نه حذف؛ فایل import حذف شده (`0`)؛ اسکریپت `1` با `run-count=0`.

**جانب‌ها و آنچه بعد از اولین اجرا باید دیده شود:**

- خواندن ترافیک ساعتی پنل نزدیک ۰۴:۰۰ (`UpdateTrafficData` در `JobInterval`) ممکن است یک‌بار شکست بخورد، چون job دیتابیس را نگه داشته است؛ خواندن ۰۵:۰۰ همان پنجره را می‌پوشاند و try/catch §۱۱ بقیه‌ی ساعت را ادامه می‌دهد. حذف به `TrafficData` محلی دست نمی‌زند (F4).
- لاگ روتر (`/log print where message~"um-session-cleanup"`): تعداد حذف‌شده و `db-size` قبل/بعد — اولین شاهد اینکه vacuum روی 7.21.4 از اسکریپت انجام شد یا نه.
- تأیید §۷: `/user-manager/session print count-only` ≈۲۲ تا ۲۳ هزار (به‌علاوه‌ی رشد) و `user monitor … once` سه کاربر جدول بالا بدون افت.

**تأیید اولین اجرا (۲۰۲۶-۱۲-۰۱، ~۱۸:۴۰ تا ۱۸:۴۴ +0330؛ فقط-خواندنی — از مسیر GRE چون آدرس ترمینال بیرون `SSH-List` بود؛ رکورد کامل سمت زیرساخت):**

- scheduler `run-count=1`، `next-run=2026-12-02 04:00:00`، اسکریپت `last-started=2026-12-01 04:00:00` — به‌موقع و فقط یک‌بار اجرا شد؛ بدون reboot از زمان نصب (uptime `1w4d10h`).
- جدول sessionها: `160516` → `23389` ردیف (`active=yes` = ۴۲؛ قبل از اجرا ۴۶)؛ صفر ردیف بستهٔ قدیمی‌تر از cutoff باقی ماند (قبل از اجرا ۱۳۸٬۰۰۷)؛ کاربران User Manager `264` دست‌نخورده.
- برش فقط روی `ended` و در نیمه‌شبِ دو روز قبل (`2026-11-29 00:00:00`): session `shahrokhm-45` که `2026-11-22 13:01:42` شروع شده و `2026-12-01 11:01:10` تمام شد **ماند**؛ دو ردیف فعالِ قبل از اجرا ماندند و هنوز به‌روز می‌شوند؛ `user monitor` سه کاربر جدول بالا بدون افت — download/upload فقط رشد طبیعی داشتند (مثلاً `shahrokhm-45`: ۷۷۳٫۳ → ۷۸۶٫۵ GiB).
- **vacuum روی 7.21.4 انجام شد:** فایل اصلی `um5.sqlite` = `3892KiB` — برای ۱۶۰ هزار ردیف خیلی کوچک است، یعنی rebuild شده (DELETE خام SQLite را کوچک نمی‌کند). `db-size` = `26.0MiB` چون WAL بین اجراها تا `22.2MiB` برمی‌گردد (~۹ هزار ردیف در روز).
- **دو محدودیت تازه (برای راستی‌آزمایی‌های بعدی):** ۱) خط `:log warning` اسکریپت (تعداد حذف‌شده) **بازیابی‌ناپذیر** است — memory log فقط ۱۰۰۰ خط با چرخش ~۱۵ دقیقه‌ای و هیچ قاعدهٔ disk-log روی روتر نیست؛ آینده با شمارش ردیف (قبل/بعد) بررسی شود، نه لاگ. کران پایینِ حذف این اجرا: `138007` (شمارش ۲۰۲۶-۱۱-۳۰)؛ عدد دقیق از دست رفت. ۲) `db-size` فقط بلافاصله بعد از اجرا پایین می‌خواند (فایل اصلی + WAL) — نشانهٔ vacuum اندازهٔ **فایل اصلی** است، نه `db-size`.
- جانبی: literal تاریخ unquoted در `print where` کنسول باز هم صفر ردیف برمی‌گرداند (F1، هم‌خانوادهٔ خطای خوانش اول که شبیه حذف اضافه دیده می‌شد). backup `um-before-cleanup-20261130.umb` هنوز روی روتر است.
- **پوشش‌داده‌نشده:** اینکه خواندن ساعتی پنل نزدیک ۰۴:۰۰ همان شب یک‌بار شکست خورد یا نه (جانب بالا) — بررسی لاگ `events-*.log` سمت پنل باز ماند.

رکورد کامل دستورها و خروجی‌ها سمت زیرساخت نگه داشته می‌شود (ارجاع حذف شد — Docs/23 D2).

اثر تخمینی با retention ۴۸ ساعت: جدول ۲۰ تا ۲۵ هزار ردیف (اندازه‌گیری ۲۰۲۶-۱۱-۳۰: ۱۳۸٬۰۰۷ کاندید، ≈۲۲٬۵۰۰ باقی‌مانده — داخل همین بازه)؛ dashboard حدود 1.4 ثانیه؛ job حدود ۳۰ ثانیه (پنجره فقط همان دو روز را برمی‌گرداند). پنجره‌ی R1 با این گام کوچک می‌شود ولی از بین نمی‌رود؛ برای ثانیه‌ای‌شدن job گام ۳ (و در انتقال، گام ۴) لازم است.

جایگزین: job ساعت ۴ در پنل با کانال دستور SSH (`ISshHandler.ConnectTo(server)` و `Execute`). وابسته به بالا بودن پنل و تانل است؛ فقط اگر شرط «آخرین sync موفق» لازم باشد انتخاب شود.

### گام ۲ — تغییرات کوچک و کم‌ریسک — اجرا شد ۲۰۲۶-۱۱-۳۰، با D4 به‌جای بند ۱

بند ۱ (توکن برای `ChangeVpnPassword`) اجرا نشد: D4 اعمال تغییر را از توکن خارج کرد. بند ۲ و سقف انتظار بند ۳ اجرا شد. کش `GetActiveConnections` و کم‌کردن درخواست‌های موازی فرانت هنوز باز است.

1. `AccountRadiusSyncUserManagerService.ChangeVpnPassword`: `using var token = await synchronization.GetToken(radius.Name);` قبل از `ConnectTo` (همان الگوی بقیه‌ی متدها) + تست هم‌شکل `SessionRadiusSyncUserManagerServiceTest`.
2. `JobInterval`: `StartAt` با تأخیر چند دقیقه بعد از start (پنجره‌ی بلاک بعد از هر deploy/publish برود) + try/catch دور `UpdateTrafficData` با لاگ خطا و ادامه‌ی job + به‌روزرسانی `JobIntervalTest`.
3. `ResourceSynchronization.GetToken(name, timeout)`: بعد از سقف (مثلاً ۳ تا ۵ ثانیه) `UserException` «بعداً تلاش کنید»؛ کش ۱۵ تا ۳۰ ثانیه‌ای per `(realm, username)` برای `GetActiveConnections`؛ فرانت‌اند درخواست‌های موازی per-account را کم کند یا به کش تکیا کند.

### گام ۳ — پنجره‌ی sync (billing-critical؛ اول طراحی، بعد کد)

جایگزینی پنجره‌ی `started > MinOpenStart` با دو کوئری روی همان اتصال:

- `?active=yes` — همه‌ی sessionهای باز (refresh counters زنده)
- `?>ended=<watermark>` — هر sessionی که بعد از watermark بسته شده (counters نهایی)، مستقل از زمان شروع

پوشش: new+closed در کوئری دوم، open در کوئری اول، previously-open-now-closed در کوئری دوم. watermark فقط بعد از `Save` موفق جلو می‌رود (crash-safe). هر کوئری یک scan سمت روتر است (با جدول ۲۰ هزار ردیف ≈1.3 ثانیه).

**تصمیم مالک (۲۰۲۶-۱۱-۲۹):** watermark به‌جای `LastStart`/`MinOpenStart` از خود داده استخراج می‌شود — `max(EndSession)` به‌ازای هر realm منهای حدود ۲ ساعت هم‌پوشانی. با این تعریف، fetch محلی (`StartSession >= from` در `TrafficDataRepository`) هم باید به همان پنجره تغییر کند، وگرنه session دیرپای که بعد از watermark بسته شده با کلید یکتای `UK_TrafficData_NasId_SessionId` (`Database/LocalDatabase/TrafficData.sql`) برخورد می‌کند.

**پیش‌نیاز (F5):** کوئری دوم روی فیلتر تاریخ API تکیه دارد. روی 7.20.6 چنین فیلتری صفر ردیف می‌دهد؛ روی VM04 (7.21.4) در §۳ کار کرد. پیش از کدنویسی این گام، `?>started=<s literal>` و `?>ended=<s literal>` روی VM04 فقط‌خواندنی (count-only با همان literal از کنسول و همان فیلتر از API، مقایسه‌ی دو عدد) تأیید شود.

جای‌های تغییر: `SessionRadiusSyncUserManagerService.GetTrafficData`، `TrafficDataRepository.LastUpdateTime`، `ServerManagementService.UpdateTrafficData`، رفتار فیلتر در `Tik4NetHandlerMoq`، تست‌های `SessionRadiusTest.GetTrafficData_*` و `ServerManagementServiceTest.UpdateTrafficData*`، و ردیف‌های مربوط در Docs/18.

### ~~گام ۴ — آزمایش `BufferedStream` (R4)~~ — به تصمیم مالک کنار گذاشته شد (۲۰۲۶-۱۱-۲۹)

### گام ۵ — تست pin برای D1 — اجرا شد ۲۰۲۶-۱۱-۳۰

تستی که `GetTrafficData(server, index)` را صدا می‌زند و روی mock، پارامتر `>started` با مقدار `index.AddSeconds(-1).ToString("s")` را assert می‌کند؛ تا کسی فرمت API را به فرمت کنسول «اصلاح» نکند. ردیف Docs/18 هم‌زمان. **یادداشت (F5):** این تست فقط شکل کوئری را pin می‌کند، نه اینکه RouterOS آن را درست ارزیابی کند؛ ارزیابی روی VM04 باید جدا تأیید شود.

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
- روی روتر: `/user-manager/session print count-only` در بازه‌ی مورد انتظار (بعد از اولین اجرا: ≈۲۲ تا ۲۳ هزار) و `user monitor` سه کاربرِ خط پایه (§۶ گام ۱) بدون افت در برابر ۱۲:۳۷ بعد از cleanup.

---

## ۸. مسیرهای اشتباه این جلسه (تکرار نشوند)

- **«تأخیر به‌ازای هر word از داخل تانل»** رد شد: `ConnectTo` فقط 0.18 ثانیه است؛ ۹٫۶ ثانیه‌ی درخواست scan سمت روتر است.
- **«فیلتر تاریخ کار نمی‌کند و همه را برمی‌گرداند»** فقط در کنسول درست است؛ در API با همان literal `T` پنجره درست برمی‌گردد (§۳).
- **stack trace خطوط 25/89** یعنی build قبل از `4fbb31b`؛ بعد از آن 34/101. هنگام مقایسه‌ی لاگ و سورس به این توجه شود.

جلسه‌ی دوم (probeها، §۹ و §۱۰):

- **«UM به پکت accounting جواب می‌دهد، هر شکلش که باشد»** — Accounting-Request با `Message-Authenticator` بی‌صدا drop می‌شود (هیچ جوابی، هیچ ردیفی؛ سه محاسبه‌ی متفاوت امتحان شد) و Access-Request بدون آن drop می‌شود (`require-message-auth: yes-access-request`). NAS ساختگی در accounting **بدون** MA و در access **با** MA می‌فرستد.
- **«`[/system clock get date]` یعنی الان»** در شرط cleanup — روی 7.20.6 string است و هیچ ردیفی نمی‌گیرد (F6)؛ cutoff باید `±Nd` داشته باشد.
- **«literal تاریخ در API همیشه کار می‌کند»** — روی 7.20.6 صفر ردیف (F5)؛ به D1 در VM04 دست نزده شد، ولی تعمیمش نادرست است.
- **«sessionهای آزمایش را می‌شود بعد از حذف کاربر پاک کرد»** — نه: بعد از `RemoveUsers`، `user` ردیف‌ها `*1`/`*2` می‌شود و هیچ فیلتر نامی آن‌ها را نمی‌یابد. پاک‌سازی probeها sessionها را **قبل** از حذف کاربر و بر اساس `nas-ip-address` (که ردیف همیشه دارد) برمی‌دارد.
- **`user monitor` بدون `once`** در exec پیوسته اجرا می‌شود و exec SSH را تا timeout نگه می‌دارد؛ شکل یک‌باره `monitor <number> once` است.
- **`[find name~"…"]` بدون `where`** خطای syntax است؛ `[find where name~"^it\\.nas\\."]` درست است.
- **index روی دیتابیس SQLite روتر** — به تصمیم مالک رد شد؛ گام ۱ با `remove` + `optimize-db` ادامه می‌یابد (روی VM تست `optimize-db` بعد از حذف ۱۰ هزار ردیف ۰٫۰۰۱ ثانیه بود).
- **گام ۴ (`BufferedStream`)** — به تصمیم مالک کنار گذاشته شد.

---

## ۹. probeهای A و B روی VM تست با NAS ساختگی (۲۰۲۶-۱۱-۲۹)

**English summary:** Probes A and B on `Mikrotik-Base` (RouterOS 7.20.6) with a fake RADIUS NAS that lives in the test project. A: User Manager builds a session from an Accounting-Start alone; counters map `download` ← `Acct-Output-Octets`, `upload` ← `Acct-Input-Octets`; closed rows persist. B: on 10,000 closed + 8 open rows — a console scan costs ~35 µs/row, an unfiltered API read ~3.2 ms/row through the tunnel, `?active=yes` is one scan; the cleanup script works and leaves `user monitor` unchanged; **the API date filter selects nothing on 7.20.6 while the console's quoted literal selects exactly the right rows** (F5).

هدف: «اول روی VM تست اندازه بگیر» (تصمیم مالک). هیچ کدی بیرون از `Backend/Tests/` عوض نشد. ابزارها در `Backend/Tests/Initializer/`: `FakeNas` (کلاینت RADIUS: Access-Request با PAP و Message-Authenticator، Accounting-Request بدون آن)، `FakeNasRouter` (فعال‌کردن UM، مدخل `/user-manager router`، ساخت/حذف کاربر از مسیر خود پنل)، `FakeNasSessions` (کاشتن ردیف بسته/باز با ۴ سوکت موازی؛ حالت «جواب می‌دهد/نمی‌دهد» را از یک پکت پیش‌آزمایش می‌آموزد). probeها در `Backend/Tests/Facts/Mikrotik/`: `MikrotikSessionProbeTest` (A و B)، `MikrotikTunnelCapacityProbeTest` (C، §۱۰) و اشتراک‌هایشان در `FakeNasProbe`. هر خط خروجی با `PROBE-A |`، `PROBE-B |`، `PROBE-C |` شروع می‌شود و همان‌طور در جدول‌های زیر آمده. هر probe در `finally` روتر را به حالت اول برمی‌گرداند (sessionها با `nas-ip-address`، مدخل router، کاربران، اسکریپت‌ها) و تعداد باقی‌مانده‌ها را چاپ می‌کند؛ گروه `Mikrotik` با ۴۶ تست دو بار پیاپی سبز شد (`cleanup_leftovers=sessions=0 users=0 routers=0`).

پیش‌نیازهای کشف‌شده برای fixture (روی اسنپ‌شات نیستند و probeها خودشان می‌سازند/برمی‌دارند):

| مورد | واقعیت روی 7.20.6 |
|---|---|
| سرویس RADIUS‌ی UM | پیش‌فرض `enabled: no` → `/user-manager set enabled=yes` لازم است (`authentication-port: 1812`، `accounting-port: 1813`، `require-message-auth: yes-access-request`) |
| مدخل NAS | `/user-manager router add name=… address=192.168.56.1 shared-secret=…` — پارامتر `address=` است، نه `ip-address=` (`expected end of command`) |
| نشانی NAS | میزبان روی `192.168.56.1` (آخرین اکتت IP روتر = ۱؛ فیلد اختیاری `NasAddress` در `TestVmOptions` برای هاست‌های WSL). روتر به درخواستِ ارسالی به `.11` از نشانی اصلی interface خود (`192.168.56.101`، DHCP) جواب می‌دهد، نه از `.11` (که `/32` است) — کلاینت فرستنده را با مقصد مقایسه نمی‌کند |
| پورت‌ها | پکت accounting به ۱۸۱۳ یا ۱۸۱۲ → جواب از **۱۸۱۳**؛ Access-Request به ۱۸۱۲ یا ۱۸۱۳ → جواب از **۱۸۱۲** |

### ۹.۱ probe A — UM از پکت‌های accounting session می‌سازد؟ **بله.**

| گام | نتیجه (`PROBE-A`) |
|---|---|
| Start (input 1234، output 5678) به ۱۸۱۳ | `code=5 from=192.168.56.101:1813 rtt_ms=0.6 authenticator=valid` |
| خواندن از API (مسیر پنل) | ۱ ردیف: `active=true nas-ip-address=192.168.56.1 acct-session-id=0bc40e9385b7 started=2026-11-29 20:30:08 ended=none download=0 upload=0` — شمارنده‌های Start نادیده گرفته می‌شوند |
| کنسول `print detail where user=…` | `status=start started=… uptime=0s download=0 upload=0 last-accounting-packet=…` |
| `needed_access` | `False` — Access-Request لازم نیست |
| Interim-Update (9,000,000 / 18,000,000 / ۳۶۰۰ ثانیه) | `download=18000000 upload=9000000` → **download = `Acct-Output-Octets`، upload = `Acct-Input-Octets`** |
| Stop (12,000,000 / 24,000,000 / ۷۲۰۰ ثانیه) | `active=false ended=2026-11-29 20:30:08 download=24000000 upload=12000000`؛ کنسول: `status=start,stop,interim,close-acked terminate-cause=um-unknown uptime=2h download=22.9MiB upload=11.4MiB` — ردیف بسته **می‌ماند**؛ `uptime` همان `Acct-Session-Time` است |
| secret غلط | هیچ جوابی از هیچ پورت، هیچ ردیفی؛ شاهد با secret درست: `code=5` از ۱۸۱۳ |
| کاربر ناموجود | هیچ جوابی، هیچ ردیفی |
| شکل فیلتر `active` در API | مقدار `true`/`false`؛ فیلتر `?active=yes` و `?active=true` هر دو match می‌شوند |

نکاتی که در جریان کشف شدند (با کلاینت مستقل در پایتون تأیید شدند): UM Accounting-Request را با `Message-Authenticator` بی‌صدا drop می‌کند؛ Access-Request با MA (RFC 2869، authenticator تصادفی) → `code=2` (Accept) از ۱۸۱۲، بدون MA → بی‌صدا. یک Access-Accept برای کاربری که session فعالی دارد، session قبلی را با `um-simultaneous-sessions` می‌بندد (`shared-users=1`)؛ چند Start هم‌زمان accounting یکدیگر را نمی‌بندند. `RemoveUsers` پنل ردیف `user-manager user-profile` را باقی می‌گذارد (`user=*1`) — رفتار از‌قبل‌موجود، فقط ثبت شد.

**نتیجه:** NAS ساختگی viable است؛ برای تست‌های session دیگر نیازی به برپاکردن کلاینت PPP (Docs/25 §۶) نیست.

### ۹.۲ probe B — جدول session: scan، فیلتر، پاک‌سازی

۱۰٬۰۰۰ ردیف بسته (Start+Stop) روی ۲۰ کاربر + ۸ ردیف باز؛ N با یک خواندن کالیبراسیون تعیین شد: ۱٬۰۰۰ ردیف در ۲٫۹ ثانیه = ۲٫۹ms به‌ازای هر ردیف → برای خواندن ۲۰ ثانیه‌ای فقط ۶٬۷۰۰ ردیف لازم بود → کفِ ۱۰٬۰۰۰ اعمال شد.

| اندازه | مقدار | نتیجه |
|---|---|---|
| کاشتن ۱٬۰۰۰ ردیف اول | ۲٬۰۰۰ پکت در ۰٫۹۴s (۲٬۱۲۰ پکت/ثانیه) | همه‌ی پکت‌ها جواب گرفتند (ack mode) |
| کاشتن ۹٬۰۰۰ ردیف بعدی | ۱۸٬۰۰۰ پکت در ۲۰٫۰s (۹۰۰ پکت/ثانیه) | نوشتن accounting روتر با بزرگ‌شدن جدول کند می‌شود |
| B1 کنسول `count-only where user="X"` | ۳۵۲ms (منهای baseline ۱ms) | **≈۳۵µs به‌ازای هر ردیف** — scan سمت روتر بدون انتقال (VM04: ≈۶۲µs) |
| B2 API بدون فیلتر (از تانل) | ۱۰٬۰۰۸ ردیف در ۳۲٫۰s | **≈۳,۲۰۰µs به‌ازای هر ردیف** (VM04: ≈۱,۳۰۰µs) |
| B3 API `?user=X` | ۵۰۱ ردیف در ۱,۶۰۵ms | هزینه‌ی انتقال است، نه scan |
| B3 API `?user=nobody` | ۰ ردیف در ۲۲۱ms | یک scan کامل، بدون انتقال |
| B4 API `?user=X&active=yes` | ۱ ردیف در ۲۲۲ms | شکل `GetActiveConnections` = یک scan |
| B5 API `?active=yes` / `?active=true` | ۸ ردیف در ۲۱۲ / ۲۱۱ms | **assert:** برابر با کنسول `count-only where active=yes` (۸ ردیف، ۳۵۷ms) ✓ |
| B6 watermark (`ended` ردیف ۲٬۵۰۰ مرتب‌شده) | انتظار ۷٬۴۹۰ ردیف بعد از آن | `2026-11-29 20:30:27` |
| B6 API `?>ended=<T literal>` | **۰ ردیف** (۲۱۵ms) | **F5: فیلتر تاریخ API روی 7.20.6 کار نمی‌کند** |
| B6 کنسول `ended>"2026-11-29 20:30:27"` | **۷٬۴۹۰** (۵۴۶ms) | **assert:** برابر انتظار ✓ |
| B6 کنسول `ended>2026-11-29T20:30:27` (بدون quote) | ۱۰٬۰۰۰ (همه‌ی ردیف‌های بسته) | F1 تأیید شد |
| B6 کنسول `ended>[:totime "…"]` | ۷٬۴۹۰ (۵۸۸ms) | متغیر time-typed هم درست است |
| B6 `started` (هر چهار شکل) | همین اعداد (۷٬۴۹۵) | |
| cleanup با `[/system clock get date]` تنها | removed **۰** | F6: string است |
| cleanup با `([/system clock get date] + 1d)` | removed **۱۰٬۰۰۰**: `remove=3.8s optimize-db=0.001s`، کل `run` ۵٫۵s | ۸ session باز ماند (**assert**) |
| `user monitor <n> once` قبل / بعد | `total-uptime: 3d11h20m total-download: 11.2GiB total-upload: 5.6GiB active-sessions: 0` / عیناً همان | **assert: F2 روی VM تست هم درست است** ✓ |
| cleanup با `([/system clock get date] - 2d)` (عبارت واقعی) | removed ۰، بدون خطا | syntax پیش‌نویس تأیید شد |
| B7 روی جدول ۸ ردیفی | کنسول `count-only where user="X"` ۴ms؛ API بدون فیلتر ۵۱ms؛ `?active=yes` ۵۱ms | سود پاک‌سازی: scan سمت روتر از ۳۵۲ms به ۴ms |

مشاهدات جانبی: `print count-only` روی جدول خالی فقط `0` چاپ می‌کند (نه `Rows: 0`)؛ نرخ پردازش accounting روتر با بزرگ‌شدن جدول پایین می‌آید (۲٬۱۲۰ → ۹۰۰ پکت/ثانیه).

### ۹.۳ نتیجه برای طرح §۶

- **گام ۱ (cleanup)** — روی VM تست تمرین شد و درست است؛ `optimize-db` بعد از حذف ناچیز است. scheduler نصب شد (۲۰۲۶-۱۱-۳۰) و اولین اجرا (۲۰۲۶-۱۲-۰۱) همان روز فقط-خواندنی تأیید شد: ۱۶۰۵۱۶ → ۲۳۳۸۹ ردیف، هیچ ردیف قدیمی‌تر از cutoff نماند، فایل اصلی SQLite به 3.8MiB rebuild شد (§۶ گام ۱).
- **گام ۳ (پنجره‌ی sync)** — `?active=yes` مطمئن است (یک scan، توافق API/کنسول). کوئری دوم (`?>ended=<watermark>`) روی 7.20.6 صفر ردیف می‌دهد: پیش از کدنویسی روی VM04 تأیید شود (F5) و VM تست به نسخه‌ی RouterOS تولید ارتقا یابد تا لایه‌ی VM همان رفتار را ببیند.
- **R4** — روی این CHR از تانل ۳٫۲ms به‌ازای هر ردیف (کندتر از VM04)؛ گام ۴ طبق تصمیم مالک کنار گذاشته شد.

---

## ۱۰. probe C — ظرفیت تانل: اتصال API دوم در حین خواندن bulk

**English summary:** Probe C on `Mikrotik-Base` (RouterOS 7.20.6, SSH.NET 2026.0.0): a first tik4net connection reads all 10,000 session rows (31–32 s) over the tunnel while a second one logs in and reads the identity. **In every variant the second connection got through while the first was still reading** — pooled `ForwardedPortLocal` (B 0.3 s and 10 s into the read), a second forward on the same raw SSH.NET session, a second pooled SSH session, and OpenSSH (same forward, two forwards, two sessions). Open ≤ 4.5 s, reply ≤ 8.4 s, the first read unchanged (31–32 s), the pooled session healthy after each variant. The stall of §1 does not reproduce here; it stays a VM04-specific open item.

پرسش §۱: «اتصال tik4net دوم روی همان `ForwardedPortLocal` در حین خواندن bulk stall می‌شود» — در VM04 سه بار دیده شد؛ علت (SSH.NET 2026.0.0 در برابر sshd RouterOS، hard-limit یا serialization، forward دوم روی همان session، session دوم) ناشناخته بود. probe روی همان جدول ۱۰٬۰۰۰ ردیفی §۹.۲: اتصال A لاگین می‌کند و کل جدول را روی یک thread می‌خواند (۳۱ تا ۳۲ ثانیه)، به‌محض شروع خواندن (یا ۱۰ ثانیه بعد) اتصال B لاگین می‌کند و identity می‌خواند (timeout خام ۶۰ ثانیه تا «serialized» از «dead» جدا شود؛ به A دست زده نمی‌شود). بعد از هر variant یک اتصال تازه از مسیر پنل (`ITik4NetHandler.ConnectTo`) بررسی می‌شود؛ اگر نگذرد `pool.Fault(...)` جلسه را می‌اندازد (در هیچ اجرایی لازم نشد).

| variant | B شروع | open | reply | در حین خواندن A جواب داد | A |
|---|---|---|---|---|---|
| C0: A بیکار، همان forward (شاهد) | — | ۲ms | ۴۷ms | — | — |
| C1: هر دو روی forward استخر (شکل §۱) | ۰٫۳s | ۱,۴۲۴ms | ۳,۳۶۵ms | بله | ۳۱٫۱s |
| C1b: همان، B ۱۰ ثانیه بعد | ۱۰٫۳s | ۴,۳۹۰ms | ۶,۵۷۰ms | بله | ۳۲٫۰s |
| C2: دو forward روی یک session خام SSH.NET | ۰٫۳s | ۲,۸۳۴ms | ۶,۳۸۴ms | بله | ۳۱٫۸s |
| C2b: هر دو روی forward اول همان session | ۰٫۳s | ۲,۹۵۹ms | ۵,۱۵۹ms | بله | ۳۲٫۰s |
| C3: session دوم (کلید +2 در استخر) | ۰٫۳s | ۲,۴۰۰ms | ۵,۵۶۱ms | بله | ۳۱٫۹s |
| C4a: OpenSSH، همان forward | ۰٫۳s | ۲,۷۶۲ms | ۶,۳۰۲ms | بله | ۳۱٫۸s |
| C4b: OpenSSH، دو forward یک session | ۰٫۳s | ۲,۹۷۴ms | ۵,۱۳۴ms | بله | ۳۲٫۱s |
| C4c: OpenSSH، دو session | ۰٫۳s | ۱,۳۹۴ms | ۲,۷۰۴ms | بله | ۳۱٫۸s |

(اعداد اجرای اول؛ در هفت اجرای کامل probe، بیشینه‌ی open ۴٫۵s و بیشینه‌ی reply ۹٫۲s بود، و در هیچ variantی A کند یا قطع نشد؛ health بعد از هر variant `ok` در ≈۴۶ms.)

**نتیجه.** روی VM تست، با هر دو کلاینت و در هر سه توپولوژی، اتصال دوم در حین خواندن bulk **همیشه** از تانل می‌گذرد. آنچه دیده می‌شود کندشدن است، نه stall: open از ۲ms به ۱ تا ۴٫۵ ثانیه و reply از ۴۷ms تا ۲٫۵ تا ۹٫۲ ثانیه — و چون OpenSSH همین را نشان می‌دهد، محل کندی سمت روتر است (زیر بار خواندن bulk)، نه SSH.NET. `Tik4NetOpenTimeoutSeconds` (۱۵s) در هیچ variantی به خطر نیفتاد. پس stall §۱ روی VM04 بازتولید نشد و به‌جای «SSH.NET مقصر است»، «مخصوص VM04» باقی می‌ماند.

**آنچه هنوز ناشناخته است:** تفاوت نسخه (7.21.4 در برابر 7.20.6)، سخت‌افزار/بار VM04 در برابر CHRِ VirtualBox، خواندن ۷۵ ثانیه‌ای ۱۵۵ هزار ردیف در برابر ۳۱ ثانیه/۱۰ هزار ردیف، و اینکه درخواست dashboard در VM04 در کدام نقطه‌ی خواندن job می‌رسد. پیشنهاد: (۱) VM تست به 7.21.4 ارتقا یابد و probe C روی آن تکرار شود؛ (۲) روی VM04، وقتی job در حال خواندن است، یک خواندن فقط‌خواندنی کوچک از API با زمان‌سنجی انجام شود (مالک، دستی) — اگر آنجا stall شد، نسخه/بار مقصر است. سقف انتظار خواندن داشبورد در ۲۰۲۶-۱۱-۳۰ اجرا شد (§۱۱)؛ کش `GetActiveConnections` هنوز باز است.

---

## ۱۱. اجرای ۲۰۲۶-۱۱-۳۰

**English summary:** Reads keep the per-server token. `GetActiveConnections` waits at most 5 seconds and then throws `UserException`; `GetTrafficData` waits without that short ceiling. Mutations, including `ChangeVpnPassword`, do not take the token. `JobInterval` first fires 5 minutes after process start, and a failure in `UpdateTrafficData` is logged while the rest of the job continues. A mock test pins the `>started` value to `index.AddSeconds(-1).ToString("s")`.

- `ResourceSynchronization.GetToken(name, wait)`: با `wait`، اگر سمافور در آن مدت آزاد نشود `WaitExpiredException` می‌دهد و سمافور را نمی‌گیرد. بدون `wait` همان انتظار نامحدود قبلی است.
- `SessionRadiusSyncUserManagerService.GetActiveConnections` با `ActiveConnectionWait` (۵ ثانیه) توکن می‌گیرد و `WaitExpiredException` را به `UserException` با پیام «چند ثانیه بعد دوباره تلاش کنید.» ترجمه می‌کند. `GetTrafficData` توکن را بدون سقف می‌گیرد.
- `CloseConnectionBySessionId`، `CloseConnectionByUsername`، و همه‌ی متدهای `AccountRadiusSyncUserManagerService` (از جمله `ChangeVpnPassword` و `SweepDeactivateUsers`) توکن نمی‌گیرند. پارامتر `ResourceSynchronization` از سازنده‌ی account sync حذف شد. بررسی مالکیت در `ConnectionApplication.CloseConnection` هنوز از `GetActiveConnections` می‌گذرد و همان سقف را می‌بیند.
- `JobInterval.StartDelayMinutes` برابر ۵ و `FirstFireAt` همان را به `StartAt` تریگر در `Application/ServiceFactory` می‌دهد. try/catch فقط دور `UpdateTrafficData` است؛ خطا با Serilog ثبت می‌شود و لیست پلن، سه سرویس موازی، و قانون کیف پول ادامه پیدا می‌کنند.
- تست pin: `SessionRadiusSyncUserManagerServiceTest.GetTrafficData_DateFilter_UsesTheSortableApiLiteral` نام `>started` و مقدار `index.AddSeconds(-1).ToString("s")` را assert می‌کند. `GetTrafficData_WithoutIndex_SendsNoStartedFilter` نبودن همان پارامتر را. این تست ارزیابی RouterOS را ثابت نمی‌کند (F5). ردیف پوشش در Docs/18 است.
