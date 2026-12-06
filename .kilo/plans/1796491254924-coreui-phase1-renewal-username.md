# Docs/38 — فاز ۱: فیلد نام کاربری VPN در فرم تمدید (نمونهٔ TODO.md:16)

مرجع: `Docs/38-coreui-ui-unification.md` §۴ فاز ۱. یک کامیت، PR مستقل.

## هدف

تبدیل input بدون استایلِ نام کاربری VPN (صفحهٔ تمدید، حالت «اکانت جدید») به الگوی کانونی Docs/38 D1: `c-input-group` + `cFormControl` — با ساختاری که وقتی پیشوند نام کاربری VPN در آینده اضافه شد، فقط یک `cInputGroupText` prepend داخل همان گروه قرار بگیرد (قرینهٔ append `@suffix` در `register.component.html:38`).

## واقعیت‌های کد (بررسی‌شده)

- فیلد فعلی: `Frontend/src/app/renewal/renewal.component.html:43-50` — `<input class="ltr" cText [(ngModel)]="newAccount.username!" />`. ویژگی `cText` **دایرکتیو CoreUI نیست** (در `@coreui/angular` چنین selector‌ای وجود ندارد و در importهای `renewal.component.ts` هم نیست) — یک attribute بی‌اثر است؛ فیلد بدون کلاس `form-control` رندر می‌شود. حذفش در TS کاری ندارد.
- منبعی برای «پیشوند نام کاربری VPN» وجود ندارد: `usernameSuffic` رجیستر (`register.component.ts:96,286`) از دامنهٔ ایمیلِ خودِ کاربرِ پنل ساخته می‌شود (بی‌ربط)، و `suggest-username` (`renewal.service.ts:39`) نام کامل VPN را پیشنهاد می‌دهد.
- spec فعلی (`renewal.component.spec.ts`، ۸۱۹ خط) هیچ assertion روی DOM این فیلد ندارد — تستِ خرید اول (خط ۴۵۱ «a first purchase estimates and submits with the realm and the plan (no account)») `suggest-username` را در سطح HTTP فلش می‌کند و `mode === 'new-account'` را assert می‌کند (خط ۴۸۶).
- i18n: لیبل `renewal.labels.vpn-username` موجود است (`Frontend/public/texts/renewal.json:27`)؛ placeholder نداریم و لازم نیست (لیبل توضیحیِ بلند بالای فیلد است).
- کامپوننت standalone است؛ template با `imports` خودِ کامپوننت کامپایل می‌شود — spec فقط اگر DOM را assert کند لمس می‌شود.

## تصمیم‌ها (ابهامات کوچک نادیده گرفته شد)

1. **بدون property مرده**: `@if (usernamePrefix)` با مقدار همیشه-تهی ساخته نمی‌شود (هیچ منبع داده‌ای ندارد — کد مرده خلاف AGENTS.md). «Slot پیشوند» **ساختاری** است: گروه input-group همین حالا جای prepend است؛ فازِ آیندهٔ پیشوند فقط یک سطر `<span cInputGroupText>` اضافه می‌کند. این انحرافِ کوچک از متن فاز ۱ Docs/38 در §۵ همان سند ثبت می‌شود.
2. **لیبل بالای فیلد می‌ماند** — سازگار درون صفحهٔ تمدید (بقیهٔ فیلدهای صفحه همه لیبلِ بالا دارند). input-group برای آیکون/واحد/پیشوند/پسوند/اکشن است، نه جایگزین لیبل.
3. **`ltr` از input به گروه منتقل می‌شود** (`class="ltr"` روی `c-input-group`) — همان الگوی رجیستر/مودال ساخت کاربر؛ قانون `.ltr` در `_custom.scss:27` با selector نزولی همچنان به input می‌رسد.
4. **بدون placeholder جدید** و بدون کلید i18n جدید — لیبل موجود کافی است.
5. **رفتار تغییری نمی‌کند**: همان `[(ngModel)]="newAccount.username!"`، همان مسیر submit/estimate، بدون `c-form-feedback` جدید (اعتبارسنجیِ این فیلد در Docs/38 فاز ۱ نیست).
6. **Docs/18 §4 در این فاز دست نمی‌خورد** — Docs/38 به‌روزرسانی ماتریس تست را به فاز ۱۰ واگذار کرده است.

## ویرایش‌ها

### ۱. `Frontend/src/app/renewal/renewal.component.html` (خطوط ۴۳–۵۰)

قبل:
```html
@if (mode === 'new-account') {
<c-card-body class="d-flex">
    <div class="w-100 mx-5 mb-3">
        <label>{{ 'renewal.labels.vpn-username' | translate }}</label>
        <input class="ltr" cText [(ngModel)]="newAccount.username!" />
    </div>
</c-card-body>
}
```

بعد:
```html
@if (mode === 'new-account') {
<c-card-body class="d-flex">
    <div class="w-100 mx-5 mb-3">
        <label>{{ 'renewal.labels.vpn-username' | translate }}</label>
        <c-input-group class="ltr">
            <input cFormControl type="text" [(ngModel)]="newAccount.username!" />
        </c-input-group>
    </div>
</c-card-body>
}
```

### ۲. `Frontend/src/app/renewal/renewal.component.ts` (بلوک import از `@coreui/angular`، خطوط ۶–۱۸)

افزودن `InputGroupComponent` به فهرست importهای موجود (کامپوننت‌ها الفبایی نمانده‌اند — در انتهای لیست کامپوننت‌ها یا کنار `ColComponent` اضافه شود، هم‌سبک بلوک فعلی). چیزی حذف نمی‌شود (`cText` هرگز import نشده بود).

### ۳. `Frontend/src/app/renewal/renewal.component.spec.ts` — تست خرید اول (خط ۴۵۱)

بعد از `expect(component.mode).toBe('new-account');` (خط ۴۸۶) یک assertion کوچک اضافه شود که الگوی Docs/38 را pin کند:

```ts
// Docs/38 phase 1: the vpn-username field is a CoreUI input-group form
// control (the no-op cText is gone)
const input = (harness.fixture.nativeElement as HTMLElement)
  .querySelector('.input-group input.form-control') as HTMLInputElement | null;
expect(input).not.toBeNull();
expect(input!.value).toBe('main'); // the suggested username
```

(الگوی دسترسی به `harness.fixture.nativeElement` از تست خط ۴۳۶ همان فایل گرفته شده — `RouterTestingHarness.fixture`.)

### ۴. `Docs/38-coreui-ui-unification.md` §۵ — ردیف فاز ۱

پر کردن ردیف «۱» در جدول گزارش اجرا: تاریخ ۲۰۲۶-۱۲-۰۵، هش کامیت، یادداشت انحراف: «slot پیشوند ساختاری است — property بی‌منبع (کد مرده) ساخته نشد؛ پیشوند آینده = یک `cInputGroupText` prepend، قرینهٔ append `@suffix` رجیستر»، تست: «assertion جدید در تست خرید اول + سوئیت فرانت کامل سبز».

## خارج از دامنه

- فیلدها/فرم‌های دیگر (فازهای ۲–۹)، رنگ‌ها، پیشوندِ واقعی نام کاربری (backend + فرم)، `c-form-feedback` برای این فیلد، Docs/18 §4 (فاز ۱۰).

## اعتبارسنجی

1. سوئیت فرانت کامل (DoD فاز طبق Docs/38 D9؛ baseline: ۳۴۷/۳۴۷ سبز طبق Docs/18):
   ```bash
   cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless
   ```
2. بازبینی بصری: `yarn start` → ورود با کاربر بدون اکانت VPN → صفحهٔ تمدید → حالت «اکانت جدید»: فیلد نام کاربری با قاب CoreUI (form-control)، جهت LTR، مقدار پیشنهادی پرشده.
3. کامیت (یکی، شامل کد + spec + Docs/38 §۵):
   `feat(renewal): coreui input-group for the vpn-username field (Docs/38 phase 1)`

## ریسک‌ها

- پایین. تنها ریسک واقعی، شکستن کامپایل template است که تست بالا فوراً می‌گیرد (standalone imports خودشان را می‌آورند).
- تغییر بصری برای کاربر نهایی: فیلد از حالت بی‌قاب به قاب تم — همین هدف TODO.md:16 است.
