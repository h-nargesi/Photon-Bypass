# 36 — محورهای دکمه‌ای فرم تمدید + محور پهنای‌باند

> **English summary**: The renewal form's axis pickers became button rows and the bandwidth axis got its UI (TODO.md lines 8–15, closing the Docs/34 D10 gap). A new shared `AxisButtonsComponent` renders one axis: time/traffic as a contiguous colored ribbon (the former selects' info/warning tones through the auto-contrast `text-bg-*` pair), users/bandwidth as evenly spread small buttons; the row stays single-line and scrolls horizontally when the options do not fit. Open axes keep Docs/34 D9 (a muted strip showing the calculator's value) — except bandwidth, whose row is hidden entirely when open (the TODO's explicit wording), so `EstimateResult.Bandwidth` was not needed. Bandwidth is the fourth instance of the form's per-axis pattern: Mbps integers, the default seeded from the account's current rate limit through the one new backend field (`PlanInfoModel.Bandwidth` ← `renew.RateLimitInMeg`), the submit gate and all payloads extended, and the plan card gained the fourth range line. The card picker's narrow-container overflow was fixed (`min-width: min(10rem, 100%)`) and its cards took a soft non-white sidebar-family tint (`#3c4b64` 8% over the card background via `color-mix`).

تاریخ: ۱۴۰۵/۰۹/۱۴ (2026-12-05). پیاده‌سازی در همین release.

## گشودن شکاف

`TODO.md` خطوط ۸–۱۵ دو خواسته داشت: بازطراحی کنترل‌های محور فرم تمدید (بیرون‌زدگی کارت‌ها؛ انتخاب کاربران به‌صورت دکمه‌های کوچک پخش‌شده؛ ترافیک/زمان نوارِ رنگی؛ رنگ واحدِ غیرسفید برای کارت‌ها) و انتخاب پهنای‌باند وقتی پلن آن را مقید کرده («اگر فعال بود بصورت چند دکمه، در غیر این صورت پنهان»). دومی همان شکاف باز Docs/34 D10 بود: پلنِ bandwidth-bound از فرم قابل خرید نبود و estimate با «مقدار پهنای‌باند را انتخاب کنید!» رد می‌شد. ستون عمودی بک‌اند از قبل کامل و تست‌شده بود (request → `EnsureAxis` → snapshot `QuoteBandwidth` → `PurchaseLimits.From` → provisioning `RateLimitInMeg`)؛ این سند فقط UI و یک فیلد wire اضافه می‌کند.

## تصمیم‌ها

| # | تصمیم |
|---|---|
| D1 | **`AxisButtonsComponent`** (`@components/axis-buttons`): همان تفکیک مالکیت `ChoiceCardsComponent` — host صاحب گزینه‌ها و مقدار انتخاب‌شده است، کامپوننت فقط رندر و کلیک گزارش می‌کند. ورودی‌ها: `options`، `selected`، `layout: 'ribbon' \| 'spread'`، `tone: 'info' \| 'warning'` (فقط ribbon)، `unit?` (پسوند کوچک روز/GB) و `disabledLabel?` (محور باز). |
| D2 | **شکل‌ها**: زمان/ترافیک = ribbon پیوستهٔ رنگی در دو ستون کنار هم (مثل چیدمان قبلی) — رنگ از `text-bg-info`/`text-bg-warning` (کنتراست خودکار، همان خانوادهٔ `bg-info`/`bg-warning` selectهای قبلی). کاربران/پهنای‌باند = دکمه‌های کوچک جدا با توزیع مساوی — سلول `flex: 1 1 0`: یک دکمه وسط صفحه، دو دکمه هرکدام وسط نیمهٔ خودشان (متن TODO خط ۱۳). ردیف تک‌خطی می‌ماند و با گزینه‌های زیاد (مضرب پایه تا سقف) اسکرول افقی می‌گیرد. حالت انتخاب = border + سایهٔ primary — هم‌زبان با کارت‌های choice. |
| D3 | **محورهای باز**: سه محور قدیمی الگوی Docs/34 D9 را نگه می‌دارند — `disabledLabel` یک strip غیرفعال muted می‌سازد که بعد از estimate مقدار محاسبه‌شده را نشان می‌دهد (جایگزین select غیرفعال). **ردیف پهنای‌باند وقتی باز است کاملاً رندر نمی‌شود** (متن صریح TODO؛ اصلاح D9 فقط برای همین محور) — مقدار محاسبه‌شده‌اش هم جایی نمایش نمی‌یابد، پس `EstimateResult.Bandwidth` لازم نشد. |
| D4 | **پهنای‌باند = نمونهٔ چهارم الگوی per-axis فرم**: `bandwidthConstrained`/`bandwidthOptions` (Mbps صحیح — بدون تبدیل واحد و بدون کپ؛ قرارداد محاسبه‌گر ۱..۲۵۵)، `selectedBandwidth`/`setBandwidth(v)`، و گسترش `syncAxisValues`/`canSubmitSelection`/`estimateRequest`/`submitNewAccount`. setterهای هر چهار محور value-taking شدند (دکمه مقدار را پاس می‌دهد؛ گاردهای select قبلی ماندند). پیش‌فرض = `PlanInfoModel.Bandwidth` — فیلد جدید wire که از `renew?.RateLimitInMeg` پر می‌شود (قانون D9: مقدار فعلی اکانت وقتی پلن ارائه می‌کند). کارت پلن سطر بازهٔ چهارم گرفت («پهنای‌باند: ۱۰ تا ۱۰۰» / «طبق پلن» — `renewal.plan.range.bandwidth`). |
| D5 | **کارت‌ها**: ریشهٔ بیرون‌زدگی `min-width: 10rem` روی کانتینر باریک بود → `min(10rem, 100%)`. پس‌زمینه = tint ملایم ۸٪ سرچشمهٔ navy کلاسیک sidebar (`#3c4b64`) با `color-mix` روی پس‌زمینهٔ کارت — theme-aware و غیرسفید در هر دو حالت روشن/تیره. نکته: این اپ sidebar رندر نمی‌کند و `--cui-sidebar-bg` خود CoreUI ۵ به body-bg resolve می‌شود، پس tint از مقدار ثابت خانواده گرفته شد نه متغیر. |
| D6 | **i18n**: کلیدهای مردهٔ `*.choise` حذف شدند — سه کلیدِ orphanشده توسط این تغییر (`monthly`/`traffic`/`simultaneousUsers`) و دو کلیدِ از-قبل-بی‌مصرف (`plan.choise`، `realm-choise`). `renewal.labels.bandwidth.title` و `renewal.plan.range.bandwidth` اضافه شدند. placeholder «انتخاب مقدار…» با دکمه‌ها موضوعیت ندارد — پیش‌فرض همان `axisDefault` است و بعد از selectPlan مقدار انتخاب‌شده دیده می‌شود. |

## تست‌ها

- **فرانت** (`renewal.component.spec.ts` بازنویسی): «the axes render as a colored ribbon and evenly spread buttons» (۱۲ سگمنت ribbon ترافیک + ۸ دکمه spread کاربران)، «an open axis renders the muted strip with the computed value» (جایگزین تست select غیرفعال — «۱۰۰ روز» روی strip)، «clicking a ribbon option picks it and quotes on it»، و پهنای‌باند: «a bandwidth-constrained plan renders the fourth axis seeded from the account» (seed ۴۰ از plan-info + لیبل + دکمهٔ selected)، «picking a bandwidth option quotes on it» (پیش‌فرض base بدون plan-info)، «the renewal payload carries the picked bandwidth axis»، «an open bandwidth axis renders no row and stays out of the payloads» (لیبل فرم غایب — سطر بازهٔ پهنای‌باند فقط روی کارت پلن). تست کارت پلن سطر «پهنای‌باند: طبق پلن» را هم assert می‌کند.
- **بک‌اند**: `PlanApplicationTest.GetPlanInfo_User1` مقدار `RateLimitInMeg` را روی moq می‌نویسد و پاس‌شدن `Bandwidth=40` را pin می‌کند؛ `GetPlanInfo_WithoutPlan` null بودنش را assert می‌کند.
- ماتریس Docs/18 §4 در همین تغییر به‌روز شد.

## باز (عمداً)

- `EstimateResult.Bandwidth` اضافه نشد — پهنای‌باندِ باز پنهان است (D3).
- سایر موارد باز Docs/34 (تطبیق مبلغ رسید با واریز واقعی، انقضای فاکتور معلق، بخش ۳ ایده ۱) دست‌نخورده.
