# Plan: Docs/38 Phase 4 — hintهای بلوکی → `c-callout`

اجرای فاز ۴ یکپارچه‌سازی CoreUI (Docs/38 §4، تصمیم D4) روی worktree جاری. همهٔ تصمیم‌ها بسته‌شده‌اند؛ این سند چک‌لیست اجراست، نه طرح باز.

## Context

- فازهای ۱، ۲، ۳، ۵، ۶ Docs/38 اجرا شده‌اند؛ فاز ۴ (کال‌اوت‌ها) هنوز دست‌نخورده. baseline تست: ۳۴۷/۳۴۸ سبز (یک قرمز از-قبل-موجود `UsersComponent` — ریشه در ردیف §۵ فاز ۱ ثبت شده؛ قابل انتظار و بی‌ربط).
- **همهٔ ویرایش‌ها فقط با مسیر نسبیِ worktree** (دام ثبت‌شدهٔ فازهای ۲ و ۶: مسیر مطلق روی checkout مخزن اصلی می‌نشیند).
- `CalloutComponent` در `@coreui/angular@5.4.3` تأییدشده: selector `c-callout, [cCallout]`، ورودی `color` → کلاس‌های host `callout callout-{color}`، `:host{display:block}`. CSS: padding 1rem، margin-y 1rem / margin-x 0، بور چپ ۴برابر؛ واریانت `secondary` موجود.
- هیچ کلید i18n ای تغییر نمی‌کند — فقط قالب، imports، spec و docs.

## قواعد طراحی (بسته‌شده)

1. hint خنثی → `c-callout color="secondary"`؛ هشدار → `color="warning"`؛ بنر نتیجهٔ تست → `[color]` بر اساس نتیجه؛ وضعیت کلید → `[color]="stored_has_key ? 'success' : 'secondary'"`.
2. داخل ستون‌های گرید `row g-3`، مارجین پیش‌فرض کال‌اوت با گاتر جمع می‌شود → utility ببند: `mt-2 mb-0` (یا مشابه) برای کال‌اتهای درون‌ستونی.
3. hintهای فیلدیِ مودال قلمرو (`servers:397/407/419`) طبق قاعدهٔ D4 («small کنار فیلد واحد می‌ماند») **small می‌مانند** — به‌عنوان انحراف مثبت در §۵ ثبت شود.
4. `profile-readonly` (`user-detail-modal:16`) همراه verify-note تبدیل می‌شود (هم‌الگو). `config-unreadable` و دو بلوک host-key کشف‌شده (الگوی `alert alert-warning` خام) داخل دامنه‌اند. گام‌های list-group مودال تست و small ماشین دست‌نخورده.

## Task list (به‌ترتیب)

### ۱. Imports — `CalloutComponent` به ۵ کامپوننت

جایگاه الفبایی: بعد از `ButtonDirective`، قبل از `CardBodyComponent` (در `user-detail-modal`: قبل از `FormDirective`):
- `Frontend/src/app/management/servers/servers.component.ts`
- `Frontend/src/app/management/plans/plans.component.ts`
- `Frontend/src/app/management/groups/groups.component.ts`
- `Frontend/src/app/management/receipts/receipts.component.ts`
- `Frontend/src/app/management/users/user-detail-modal.component.ts`

### ۲. `servers.component.html` (۷ بلوک)

| خط فعلی | تبدیل |
|---|---|
| 237-239 | capacity-hint small → `c-callout color="secondary" class="mt-2 mb-0"` (داخل همان `col-md-6`) |
| 271-276 | config-after-create small + `div.col-12` → فقط `c-callout color="secondary" class="mb-0"` (wrapper حذف) |
| 294-296 | transport-stored small → `c-callout color="secondary" class="mb-0"` (wrapper col-12 chip-row می‌ماند) |
| 361-362 | دو small (key-status + key-hint) → یک `c-callout [color]="stored_has_key ? 'success' : 'secondary'"` با دو div: سطر status + سطر hint (`text-body-secondary`) |
| 331-333 | `div.alert.alert-warning` (config-unreadable) → `c-callout color="warning"` |
| 457-466 | بنر نتیجهٔ تست `p.mb-3` → `c-callout [color]="test_state === 'passed' ? 'success' : 'danger'"` (badge و small ماشین داخلش می‌مانند) |
| 483-497 | دو `div.alert.alert-warning.mb-0` (host-key کشف‌شده) → `c-callout color="warning"` ×۲ |

### ۳. `plans.component.html` (۴ بلوک)

| خط فعلی | تبدیل |
|---|---|
| 9 | hint صفحه `p.text-body-secondary` → `c-callout color="secondary"` |
| 111-135 | caption پایه/سقف: `div.col-12` داخل row حذف؛ `mb-3` از row برداشته شود؛ کال‌اوت `secondary` بعد از row قرار گیرد |
| 159 | calculator-hint div → `c-callout color="secondary" class="mb-0"` |
| 169 | tester-hint div → `c-callout color="secondary" class="mt-0 mb-2"` (داخل پنل بوردار — دوبل‌شدن فاصله با `p-3` نگیرد) |

### ۴. سه قالب دیگر

- `groups.component.html:9` — hint صفحه → `c-callout color="secondary"`
- `receipts.component.html:19` — hint → `c-callout color="secondary" class="mb-2"`
- `user-detail-modal.component.html:16-18` و `82-84` — profile-readonly → `c-callout color="secondary"`؛ verify-note (`p.form-text.mt-3.mb-0`) → `c-callout color="secondary" class="mb-0"`

### ۵. `servers.component.spec.ts` (۳ اصلاح + ۲ assertion جدید)

1. خط ۱۹۷ (تست اسکرول): `modal.querySelectorAll('small.text-body-secondary')` → `modal.querySelectorAll('c-callout')` — وگرنه آرایه خالی و کرش.
2. خط ۷۳۱: `'.alert-warning'` → `'.callout-warning'`.
3. خط ۷۴۲: `'.alert-warning'` → `'.callout-warning'` — بدون این اصلاح کرash قطعی (null).
4. در تست فرم ساخت (حدود خط ۱۴۴): `expect(modal.querySelectorAll('c-callout').length).toBe(2)` + اولین کال‌اوت کلاس `callout-secondary` دارد (Docs/38 D4).
5. در تست مودال کانفیگ موجود (حدود خط ۷۰۰): `c-callout.callout-success` برای وضعیت کلید ذخیره‌شده.

### ۶. `groups.component.spec.ts` (۱ assertion)

در اولین تست: `fixture.nativeElement.querySelector('c-callout.callout-secondary')?.textContent` شامل «گروه فقط برای ادمین است».

### ۷. اجرای تست‌ها

```
cd Frontend
yarn test --watch=false --browsers=FirefoxHeadless
```
انتظار: ۳۴۷/۳۴۸ (تنها قرمز همان UsersComponent از-قبل-موجود). اول می‌شود specهای پنج کامپوننت را با `--include` ایزوله اجرا کرد.

### ۸. مستندات (در همان تغییر)

- `Docs/38-coreui-ui-unification.md` §۵: پرکردن ردیف فاز ۴ (کامیت‌ها، انحراف‌ها: hintهای قلمرو small ماندند؛ config-unreadable/profile-readonly داخل دامنه آمدند؛ کال‌اوت کلید یکی شد با رنگ وضعیت).
- `Docs/18-test-coverage.md` §4 بخش Docs/38: ردیف D4 (کال‌اوت‌ها + تست‌های pin).
- §۶ Docs/38: یک بند بازبینی بصری (روشن/تیره) به مالک.

### ۹. کامیت

`feat(frontend): block hints become CoreUI callouts (Docs/38 phase 4)` — کد + spec + docs در یک کامیت (الگوی فاز ۵) یا کامیت docs جدا (الگوی فازهای ۳/۶). بدون فشار (push) مگر به‌صورت صریح خواسته شود.

## Risks

- دام مسیر مطلق (بالا) — با `git status`/`git diff` قبل از کامیت راستی‌آزمایی شود که فقط فایل‌های worktree تغییر کرده‌اند.
- کال‌اوت درون‌ستونی بدون utility، فاصله دوبل با `g-3` می‌سازد — طبق جدول‌ها utility ببند.
- تست اسکرول بدون اصلاح کوئری، کرش می‌کند (آیتم ۵.۱).

## Validation

1. سوئیت کامل Firefox headless — ۳۴۷/۳۴۸.
2. `git diff` فقط ۵ قالب + ۵ ts + ۲ spec + ۲ docs را نشان دهد.
3. بازبینی بصری (مالک): مودال سرور/کانفیگ/تست، ویرایشگر پلن، گروه‌ها، رسیدها، مودال جزئیات کاربر — دو مود روشن/تیره.

## Open questions

هیچ — همهٔ تصمیم‌ها در «قواعد طراحی» بسته شده‌اند.
