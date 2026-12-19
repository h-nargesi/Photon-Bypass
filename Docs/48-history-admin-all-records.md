# ۴۸ — تاریخچه: ستون توضیحات + همه‌ی رکوردها برای ادمین

> **English summary**: Decision record for the two history-page defects recorded in `Archive/todo-done.md` — «مشکلات صفحه تاریخچه». **(1)** The description column never rendered: the data, the `HistoryRecord.description` field, the API mapping and the `history.columns.description` label all existed — only `displayedColumns` and the template lacked the column. **(2)** An admin saw only their own rows: the page always queried one `target` (`targetName ?? self` → `WHERE Target=@user_id`). Fixed with a **separate admin-only endpoint** `GET /api/account/history/all` (`page`/`from`/`to`/`search` → `PagedResult<HistoryModel>`) — the per-target endpoint and every non-admin flow are untouched (D1). The gate is the type ladder (`AtLeast(Admin)`, D2). The table gains the description column and the per-row «کاربر» (target) + «صادر کننده» (issuer, null → «سیستم») columns in admin mode, fixing the old header/cell mismatch where «صادر کننده» labeled the target (D3). Server search is a parameterized LIKE over Title/Description/Value plus the target username through a join, debounced ~300 ms in the frontend (D4). Paging follows the wallet pattern: `count(*)` + `order by Id desc offset/fetch`, page size 20 (D5). Deactivated users' rows stay visible in the all-records listing (D6). Follow-up (2026-12-11, D8): both reads answer newest-first — the per-target `GetHistory` gained `order by Id desc` — and the table's column balance is deterministic (`table-layout: fixed`; the always-short columns carry fixed rem widths with ellipsis, only the description column is fluid — the old leftover `td, th { width: 25% }` rule was the imbalance). — implemented 2026-12-09.

تاریخ: ۲۰۲۶-۱۲-۰۹

---

## ۱. مسئله و ریشه

قلمِ «مشکلات صفحه تاریخچه» در `Archive/todo-done.md` — «ستون توضیحات نمایش داده نمی‌شود / برای کاربر ادمین باید همه رکوردها را نمایش دهد».

**عیب ۱ — ستون توضیحات (کاملاً فرانت‌اند):** داده و قرارداد کامل موجود بود — `History.Description NVARCHAR(127)` (`History.sql:16`)، `HistoryModel.Description` (نگاشت در `AccountApplication.GetHistory`)، `HistoryRecord.description?` و برچسب `history.columns.description` («توضیحات») — فقط `displayedColumns` و قالب ستون نداشتند. تقریباً همه‌ی نویسنده‌های History مقدار `Description` را پر می‌کنند، پس ستون خالی نمی‌ماند.

**عیب ۲ — ادمین فقط ردیف‌های خودش:** زنجیره‌ی `history.component.ts` → `user_service.targetName` (خود کاربر وقتی چیزی انتخاب نشده) → `job.Target = target ?? Username` → `HistoryRepository.GetHistory(owner.Id)` با `WHERE Target = @user_id`. دیدن کاربر دیگر فقط با انتخاب target از پیکر هدر ممکن بود (ناحیه‌ی ادمین = همه‌ی کاربرانِ **فعال**)؛ ردیف‌های کاربر غیرفعال هیچ راهی نداشتند.

## ۲. تصمیم‌ها

| # | تصمیم |
|---|---|
| D1 | **Endpoint جدا، admin-only**: `GET /api/account/history/all` با `page` + query `HistoryRequest` (from/to) + `search` → `ApiResult<PagedResult<HistoryModel>>`. endpoint فعلی `/api/account/history` و رفتار کاربر عادی/تارگتِ به‌نیابت **دست‌نخورده** — ریسک کمینه، منطبق متن TODO. کنترلر با `LoadJobContextAsync()` بدون target، DTO موجود `HistoryRequest` بازاستفاده؛ DTO جدید لازم نشد. |
| D2 | **فقط Admin** (مصوبه‌ی مالک): گیت در لایه‌ی application بعد از `LoadJobContextAsync` — `ResolveActor()` (همان `ISelfServiceGuard`) + `actor.Type.AtLeast(PanelUserType.Admin)` (قاعده‌ی نردبان Docs/40)؛ غیر از آن `UserException` 403 («مشاهده‌ی همه رکوردها فقط برای ادمین مجاز است!»). Manager مثل امروز per-target می‌ماند. تریگر فرانت: `isAdmin && !viewingOtherUser` (نمای پیش‌فرض خودِ ادمین = همه؛ هر target انتخاب‌شده = همان کاربر). |
| D3 | **ستون‌ها**: توضیحات بعد از «عنوان» (هر دو حالت). در حالت ادمین: «کاربر» (target **هر ردیف**، resolve با batch `GetUsernamesByUserId`) + «صادر کننده» (issuer). در حالت کاربر/تارگت: «صادر کننده» = issuer واقعی — رفع ناهم‌خوانی قدیمی که هدر «صادر کننده» (`history.json`) داشت ولی سلول، target درخواست را چاپ می‌کرد. issuer خالی (رخدادهای سیستم/job/لاگین) → «سیستم». برچسب `history.columns.target` → «کاربر»، کلید جدید `columns.issuer` → «صادر کننده». |
| D4 | **جستجوی متنی سمت سرور** (مصوبه‌ی مالک): پارامتر `search` — LIKE پارامتری روی `Title`/`Description`/`Value` **+ نام کاربرِ ردیف از join به PanelUser**؛ فرانت در حالت ادمین با debounce ~300ms (الگوی user-picker، Docs/47) می‌فرستد؛ حالت کاربر عادی همان فیلتر client-side امروز. wildcardهای `%`/`_` عمداً پذیرفته‌اند (ادمین-only). |
| D5 | **صفحه‌بندی = الگوی wallet** (`WalletRepository.GetHistory`): `count(*)` + `order by Id desc offset @skip rows fetch next @take rows only`؛ اندازه‌ی صفحه ۲۰ (همان wallet)؛ «همه رکوردها» نامحدود است و الگوی سقف‌دار/بدون صفحه‌بندیِ `/renewals` (شکایت TODO) تکرار نمی‌شود. `order by Id desc` روی PK کلاستر — بدون ایندکس جدید. سورت ستونی در حالت ادمین غیرفعال (`matSortDisabled`) — ترتیب = newest-first سرور؛ حالت کاربر sort امروز می‌ماند. |
| D6 | **ردیف کاربر deactivated در لیست همه دیده می‌شود** (resolve با id، بدون `GetActiveUser`)؛ مسیر per-target برای کاربر غیرفعال همچنان بسته است (خارج دامنه — ردیف‌ها در لیست همه قابل مشاهده‌اند). |
| D7 | **مسابقه‌ی هویت در اولین load**: انتخاب endpoint نیازمند شناسایی است — `ngOnInit` ابتدا `user_service.user()` را resolve می‌کند بعد اولین درخواست می‌فرستد؛ `onTargetChanged` موجود reload می‌کند. |
| D8 | **ترتیب و عرض ستون‌ها** (پیگیری مالک، ۲۰۲۶-۱۲-۱۱): هر دو خوانش **newest-first** جواب می‌دهند — `GetAllHistory` از قبل `order by Id desc` داشت؛ `GetHistory` (per-target) هم `OrderBy Id desc` گرفت و moq آن mirror شد (کامپوننت هیچ‌وقت ترتیب را عوض نمی‌کند — تست فرانت پین کرد). عرض ستون‌ها: ریشه‌ی عدم تعادل قانون قدیمی `td, th { width: 25% }` (باقی‌مانده‌ی چیدمان ۴-ستونه) بود؛ جدول `table-layout: fixed` گرفت و ستون‌های همیشه-کوتاه (زمان/کاربر/صادرکننده/دسته/عنوان/مقدار) عرض ثابت rem + `nowrap`/ellipsis دارند — فقط توضیحات کشسان است و باقی فضا را می‌گیرد. قواعد مرده‌ی scss (۲۵٪، `.filter`، `td.col-value` بی‌جفت) حذف شدند. |

## ۳. پیاده‌سازی

- **ریپازیتوری** (`IHistoryRepository`/`HistoryRepository`): `GetAllHistory(from, to, search, page, page_size) → (Rows, TotalCount)` — count + صفحه با همان join (جستجوی username بخشی از قرارداد D4)؛ پارامترها anonymous-type (قاعده‌ی بدون ریسک تزریق). `GetHistory` هم `OrderBy Id desc` گرفت (D8).
- **اپلیکیشن** (`IAccountApplication`/`AccountApplication`): `GetAllHistory(page, from, to, search)` — گیت D2، اعتبارسنجی `page ≥ 1` (پیام wallet)، resolve یک‌باره‌ی نام‌های target ∪ issuer، `PagedResult<HistoryModel>` (page-size ثابت ۲۰). تزریق `Lazy<ISelfServiceGuard>` مطابق الگوی سایر applicationها.
- **کنترلر** (`AccountController`): `[HttpGet("history/all")]` — `HistoryRequest` query + `page = 1` + `search`.
- **فرانت**: `HistoryService.loadAll`؛ `HistoryRecord.issuer`؛ `history.component` — حالت all (آرایه‌ی صفحه + paginator سمت سرور + search debounce + سورت غیرفعال) و حالت کاربر (همان `MatTableDataSource`/فیلتر/سورت امروز) روی یک جدول با `displayedColumns` داینامیک و دو شاخه‌ی paginator؛ `history.json` برچسب‌های D3 + `issuer-system` («سیستم»).
- **moq**: `HistoryRepositoryMoq.GetAllHistory` — mirror ترتیب/صفحه‌بندی/تاریخ/متن (جستجوی username فقط در تست real-DB).

## ۴. تست‌ها

- **unit (moq)** — `AccountAppTest`: `GetAllHistory_IsAdminOnly` (customer/manager → 403، ادمین → 200، page نامعتبر)، `GetAllHistory_ReturnsEveryUsersRowsWithPerRowTargetAndIssuerNames` (ترتیب Id desc، target/issuer هر ردیف، ردیف کاربر غیرفعال)، `GetAllHistory_PagesNewestFirstAndAppliesTheSearch`.
- **DB واقعی** — `HistoryRepositoryTest.GetAllHistory_PagesNewestFirstAndSearchesTextAndUsername`: صفحه‌بندی/ترتیب نزولی، search روی Title/Description/Value/username، پنجره‌ی from/to، صحت count (توکن‌های یکتا `AllH*` برای isolation از کاتالوگ اشتراکی؛ cleanup در finally)؛ `GetHistory_ReturnsNewestFirst` (D8: ترتیب نزولی خوانش per-target).
- **فرانت** — `history.component.spec.ts` (۱۰ spec): برچسب issuer/«سیستم»، mount با resolve هویت، درخواست بدون target در حالت عادی، from/to، حفظ ترتیب دریافتی سرور (newest-first — D8)، target انتخاب‌شده، حالت ادمین (`/history/all` + page + ستون‌های کاربر/issuer/توضیحات در DOM)، صفحه‌ی بعد با `onPage`، search debounce، بازگشت به per-target با انتخاب target.

اجرای همین نشست: بک‌اند `--filter 'Prerequisite!=Vm'` = **۱۲۲۲/۱۲۲۲ سبز** (۱۲۲۱ + `GetHistory_ReturnsNewestFirst`)؛ فرانت FirefoxHeadless = **۳۷۹/۳۷۹ سبز**؛ `yarn check-theme` پاک. رفع جانبی: `user-picker.component.spec.ts` به `type`/بولی‌های مشتق مهاجرت شد (`AccountRole`/`role`/`allowSelfService` از Docs/40 حذف شده بودند و spec کامپایل نمی‌شد — ازپیش‌خراب، بی‌ربط به این تغییر).

## ۵. باز / خارج از دامنه

- دیدن per-target کاربر **غیرفعال** (مسیر بسته؛ ردیف‌ها در لیست همه قابل مشاهده‌اند) — اگر روزی خواسته شد، به Docs/31 (دسترسی وضعیت‌ها) گره می‌خورد.
- Manager بدون target → ردیف‌های زیرمجموعه (D2 عمداً admin-only).
- معنای حسابرسی Issuer در تسویه — همان نکته‌ی باز Docs/40 D8 (payer تزریق‌شده در JobContext، نه actor)؛ اینجا فقط سطح نمایش.
- ستون VpnAccountId در جدول (رخدادهای account-scoped) — خواسته نشده.
- کلید مرده‌ی `columns.price` («هزینه») در `history.json` ماند — قیمت در ستون مقدار با `printMoney` چاپ می‌شود (Docs/35).
- mock برای endpoint جدید در `fake-data.ts` (حالت dev-fake) — خواسته نشد.
