# فاز ۶ Docs/38 — رنگ‌ها به متغیرهای تم (بررسی‌شده و اصلاح‌شده)

اجرای فاز ۶ سند `Docs/38-coreui-ui-unification.md` (TODO.md:16). این طرح حاصل بازبینی فاز است و دو خطای متن فاز را اصلاح می‌کند.

## یافته‌های بازبینی (نسبت به متن فاز در Docs/38)

1. **`--cui-gray-*` وجود ندارد** — CoreUI v5 (مطابق BS5) فقط theme-colorها و body/border توکن‌ها را CSS var می‌کند؛ grayها نه، و هیچ‌جای اپ هم استفاده نشده. نگاشت scrollbar اصلاح شد: `--cui-secondary-color` (thumb) و `--cui-body-color` (hover). جلسهٔ اجرا باید بند D2 و ردیف فاز ۶ سند را هم اصلاح کند.
2. **hero خانه اسکریم مشکی ثابت می‌ماند** — متن hero همیشه سفید روی عکس است در هر دو مود؛ توکنِ حالت-دار اینجا غلط است. `#0003` → `rgba(0, 0, 0, 0.2)` (همان مقدار، خوانا، hex نیست).
3. **کلاس‌های مرده در `home.component.html:141`** — `w-=100` و `bg-sucess` (تایپو، هیچ کلاسی رندر نمی‌کنند) حذف می‌شوند؛ حذفشان بدون دلتای بصری است.
4. **`node_modules` غایب است** در این worktree — قبل از تست: `cd Frontend && yarn install`.
5. **درخت کاری کثیف است** — تغییرات commit-نشدهٔ فاز ۱ در `renewal.component.{html,ts,spec.ts}` (میدانِ یک session دیگر) و فاز ۲ (`servers.component.*`) نیز هم‌زمان در جریان است. فاز ۶ **هیچ فایل مشترکی** با هیچ‌کدام ندارد (تفییر فایل‌هایش: `_theme.scss`، `_scrollbar.scss`، `dashboard.scss`، `choice-cards.scss`، `home.{scss,html}`، `history.component.html`)؛ `git add` فقط با فهرست صریح فایل‌های همین فاز، هرگز `git add -A` (`.kilo/` هم untracked است — stage نشود). تنها نقطهٔ اشتراک متنی `Docs/38` است: فاز ۶ ردیف §۵ خودش و بند D2 را ویرایش می‌کند، فازهای ۱/۲ ردیف خودشان را — اگر قبل از کامیت فاز ۶ کامیت شدند، قبل از کامیت rebase روی آنها.
6. **fallback درون `var()` مجاز است** (قاعدهٔ D8) — fallbackهای موجود می‌مانند.
7. **specها بدون تغییر** — `history.component.spec.ts` هیچ class-assertion ندارد (بررسی شد) و `home.component.spec.ts` سطح سرویس است؛ تست جدیدی اضافه نمی‌شود پس Docs/18 §4 بدون تغییر می‌ماند. Docs/38 §5 ردیف ۶ به‌روز می‌شود.

## وظایف مرتب

1. `cd Frontend && yarn install`
2. `Frontend/src/scss/_theme.scss` — اضافه به ابتدای فایل:
   ```scss
   :root {
     --brand-telegram: #26a5e4;
   }
   ```
3. `Frontend/src/app/dashboard/dashboard.component.scss:12-14` — `.bg-telegram { background-color: var(--brand-telegram); }`
4. `Frontend/src/app/@components/choice-cards/choice-cards.component.scss:2` — `--choice-tint: var(--cui-dark, #3c4b64);` (امروز `#3c4b64` هاردکد است؛ `--cui-dark` مقدار همان navy است پس دلتای بصری صفر — فقط تم-پیرو می‌شود؛ در دارک‌مود هم درست می‌ماند).
5. `Frontend/src/app/history/history.component.component.html` خط ۶۴:
   `class="digits {{ 'bg-light-' + getColor(row.type) }}"` → `class="digits {{ 'text-bg-' + getColor(row.type) }}"`
   (کلاس‌های `bg-light-*` در CoreUI v5 تعریف نشده‌اند — رنگ‌بندی فعلی مرده است؛ `text-bg-*` کنتراست خودکار، هم‌خانوادهٔ axis-buttons/badgeها. آرایهٔ `COLORS` دست نمی‌خورد.)
6. `Frontend/src/app/home/home.component.scss` — جدول نگاشت:

   | خط | الان | جدید | دلیل |
   |---|---|---|---|
   | 25 | `background-color: #0003;` | `background-color: rgba(0, 0, 0, 0.2);` | اسکریم ثابت hero — متن سفید روی عکس در هر دو مود (یافتهٔ ۲) |
   | 45 | `background-color: #478ac9;` | `background-color: var(--cui-info);` | CTA آبی → آبیِ تم (تغییر ته‌رنگ جزئی عمدی) |
   | 69 | `fill: #db545a;` | `fill: var(--cui-danger);` | آیکون سرخ → danger تم |
   | 87 | `color: #666;` | `color: var(--cui-secondary-color);` | متن muted |
   | 92 | `color: black;` | `color: var(--cui-body-color);` | هم‌راستا با تم |
   | 95 | `border-bottom: 2px solid #db545a;` | `border-bottom: 2px solid var(--cui-danger);` | زیرخط لینک |
   | 101 | `background-color: #444;` | `background-color: var(--cui-dark, #3c4b64);` | باند تیرهٔ فوتر → navy برند (هم‌خانوادهٔ tint کارت‌ها) |
   | 102 | `color: #eee;` | `color: var(--cui-light, #ebedef);` | متن روی باند تیره |

   `color: white` (خط ۱۲) می‌ماند — متن روی عکس/CTA همیشه سفید.
7. `Frontend/src/app/home/home.component.html:141` — `<div class="h-100 w-=100 bg-sucess">` → `<div class="h-100">`.
8. `Frontend/src/scss/_scrollbar.scss`:
   - خط ۶: `scrollbar-color: var(--cui-body-color, #444) transparent;`
   - خط ۲۲: `background: var(--cui-secondary-color, #999);`
   - خط ۲۸: `background: var(--cui-body-color, #444);`
   - خطوط track/بوردر (`var(--cui-body-bg, #fff)`) دست نمی‌خورند.
9. **Docs/38** — (a) ردیف §۵ فاز ۶: تاریخ، کامیت‌ها، انحراف‌ها (اصلاح gray، تصمیم scrim، حذف کلاس‌های مرده)؛ (b) اصلاح بند D2 و ردیف فاز ۶: `_scrollbar.scss → --cui-gray-600/800` → نگاشت واقعی (`--cui-secondary-color`/`--cui-body-color`).
10. `yarn test --watch=false --browsers=FirefoxHeadless` (از `Frontend/`). اگر تنها خطاهای گزارش‌شده مربوط به فایل‌های در-جریانِ فاز ۱ (renewal) یا فاز ۲ (servers) بود (کار sessionهای دیگر)، دوباره با `--include` محدود به specهای همین فاز اجرا و در §۵ یادداشت شود؛ فاز ۶ فایل‌های آن دو فاز را «فیکس» نمی‌کند.
11. کامیت (فهرست صریح فایل‌ها):
    - `feat(frontend): replace hard-coded colors with CoreUI theme variables (Docs/38 phase 6)` — کد
    - `docs: record Docs/38 phase 6 execution and fix the scrollbar var mapping` — بند ۹

## اعتبارسنجی

- گپ پذیرش (باید دقیقاً این بماند، هیچ چیز دیگری):
  ```bash
  grep -rnE "#[0-9a-fA-F]{3,8}\b" Frontend/src --include="*.scss" --include="*.html" --include="*.ts" | grep -v spec
  ```
  - `_theme.scss`: `--brand-telegram: #26a5e4` (برند — مجاز)
  - fallbackهای داخل `var()`: `choice-cards` (`#3c4b64`)، `_scrollbar` (`#444/#999/#fff`)، `captcha-input` (`#d8dbe0`)، `user-account-row` (`#321fdb`)، `default-layout` (`#aab3c5/#cfd4de`)
  - `@icons/logo.ts` (`#cf2f4c` برند) و fallbackهای `traffic-chart.component.ts` (هر دو خارج از دامنه — Docs/38 §6)
  - `home.component.scss` و `dashboard.component.scss`: **صفر**
- تست‌ها سبز (بند ۱۰).
- چک‌لیست بازبینی بصری مالک (روشن+تیره): کارت تلگرام داشبورد، کارت‌های choice فرم تمدید (باید بی‌تغییر باشد)، ستون مقدار تاریخچه (الان رنگ می‌گیرد)، صفحهٔ فرود (دکمه/آیکون/فوتر/اسکریم)، اسکرولبار لیست بلند.

## خارج از دامنه

- fallbackهای `traffic-chart.component.ts` و `default-layout` (`--cui-gray-400/500` با fallback — کار می‌کنند، allowed per D8).
- الگوی فرم‌ها/کلاس‌های دیگر (فازهای ۱–۵، ۷–۹)؛ فایل‌های renewal (میدان فاز ۱).
- گارد CI برای hex (فاز ۹).

## ریسک‌ها

- `--cui-dark`/`--cui-light` اگر روزی در تم سفارشی تغییر کنند، فوتر خانه و tint کارت‌ها همراه تم می‌روند — خواستهٔ D2 است نه ریسک؛ fallbackها مقدار امروز را تضمین می‌کنند.
- `text-bg-*` روی سلول تاریخچه تغییر بصری عمدی است (رنگ‌بندی مردهٔ امروز زنده می‌شود) — تصمیم ثبت‌شدهٔ D2.
- تداخل کاری با فازهای ۱ و ۲ در-progress: هیچ فایل مشترکی وجود ندارد؛ تنها با stage صریح و rebase روی کامیت‌های Docs/38 آنها مهار می‌شود (بند ۵ یافته‌ها).
