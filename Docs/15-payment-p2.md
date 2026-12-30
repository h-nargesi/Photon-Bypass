# Docs/15-payment-p2.md — طراحی فاز P2: پرداخت کارت‌به‌کارت و کیف پول

> **English summary**: Final design and implementation spec for audit phase P2, replacing the original "fix frontend payment contract" scope with the product owner's design (`Archive/peyment-P2.md`). Two payment paths (wallet top-up, direct plan payment), manual card-to-card with receipt registration as the only money-in channel (no gateway, no OCR in P2), a `Verifying` transaction state whose credit counts immediately, invoice netting against wallet balance, and a backend-only wallet-threshold deactivation rule. The admin approval/rejection that P2 deferred landed later as the receipt-review phase (IDEAS 6 — the last section of this file: receipt queue, approve/reject, and the debt cascade). All findings below were verified against code on 1405/07 (2026-10).
>
> **فارسی**: طراحی نهایی و مشخصات اجرایی فاز P2 ممیزی. دامنه از «اصلاح قرارداد API پرداخت فرانتند» به طرح جدید صاحب محصول ارتقا یافت. مسیرهای پرداخت، مدل داده، قرارداد API، حسابداری هر مسیر، تست‌ها و دیپلوی اینجا ثبت شده است.

The finance implementation in [Docs/57](57-finance-phase2-receipts-and-blocking.md) supersedes this record's counted-balance, receipt-review, direct-adjustment and financial-blocking rules.

## منابع

| سند | نقش |
|---|---|
| `Archive/peyment-P2.md` | سند طراحی اولیه صاحب محصول (متن اصلی + تصمیمات جلسه ۱۴۰۵/۰۷ در انتهای آن) |
| این فایل | مشخصات فنی قابل اجرا + تصمیمات قطعی + یافته‌های راستی‌آزمایی‌شده |
| `Docs/14-defects-audit.md` | فاز P0–P5 ممیزی؛ آیتم‌های C3 و M25 داخل همین فاز حل می‌شوند |

## تصمیمات قطعی (جلسه ۱۴۰۵/۰۷)

| موضوع | تصمیم |
|---|---|
| درگاه پرداخت آنلاین | **وجود ندارد**؛ کانال ورود پول فقط کارت‌به‌کارت است. سوال باز P2 در `Docs/14` (طراحی `payment-request`/redirect) منسوخ شد. |
| مسیرهای پرداخت | ۱) افزایش موجودی کیف پول ۲) پرداخت مستقیم پلن (بعد از تایید پلن، صفحه فاکتور با انتخاب روش: کیف پول / کارت‌به‌کارت) |
| صفحه فاکتور | **همیشه** بعد از تایید پلن نمایش داده می‌شود؛ اجرای فوریِ مسیر موجودی-کافی حذف می‌شود و «پرداخت از کیف پول» با دکمه تایید روی فاکتور انجام می‌شود |
| خالص‌سازی (netting) | اگر موجودی کافی نباشد، مبلغ کیف پول از فاکتور کسر و «مبلغ قابل پرداخت» نشان داده می‌شود؛ `payable = قیمت − موجودی` (موجودی منفی بدهی را اضافه می‌کند) |
| رسید | تصویر **یا** متن (XOR — فقط یکی قابل درج است)؛ یک رسید برای هر فاکتور |
| مدل اعتبار | با **ثبت رسید** تراکنش به وضعیت `Verifying` می‌رود و اعتبار آن **بلافاصله** معتبر است (در موجودی شمرده می‌شود): پلن فعال می‌شود یا موجودی بالا می‌رود |
| OCR (تبدیل تصویر به متن) | Tesseract برای **فازهای بعدی** پذیرفته شد؛ در P2 نیست. تصویر برای بررسی ادمین ذخیره می‌شود؛ متن رسید = تایپ کاربر |
| پنل ادمین | **فاز جداگانه** (پنل هنوز شروع نشده). صفحات و endpoint های تایید/رد تراکنش و کسر اعتبار در رد (`Verifying→Failed`) آنجا می‌آیند. P2 فقط مدل داده را آماده می‌کند. |
| اطلاعات کارت به کارت | شماره کارت/بانک/صاحب حساب از `appsettings` خوانده و در صفحه فاکتور/پیش‌نمایش نمایش داده می‌شود |
| آستانه کیف پول | **در P2 فقط بک‌اند**: تنظیم آستانه + بررسی دوره‌ای + غیرفعال/فعال‌سازی کانفیگ‌ها در همه سرورها (بدون تغییر `Account.IsActive` — کاربر باید بتواند وارد شود و بپردازد) |
| `payment-callback` | endpoint حذف می‌شود (بدون caller معتبر، بدون درگاه، `TODO: check token` حل‌نشده)؛ منطق settlement در endpoint های جدید بازی‌استفاده می‌شود |
| C3 و M25 ممیزی | اصلاحات قرارداد API و double-submit داخل همین فاز انجام می‌شوند |

## یافته‌های راستی‌آزمایی‌شده روی کد فعلی (پایه طراحی)

1. فرانتند به `PLAN_API_URL` (`'/plan'`) زنگ می‌زند ولی بک‌اند در `BillingController` روی `/api/billing/...` سرو می‌کند — همه فراخوانی‌های پرداخت 404 (`Frontend/src/app/payment/payment-service.ts:10,17`، `payment-modal.service.ts:11`، `app-api-url.ts:6`).
2. `payment-request` اصلاً در بک‌اند وجود ندارد؛ مودال افزایش موجودی مرده است (`payment-modal.component.ts:65`).
3. `isNumber(code)` روی string همیشه false → صفحه payment همیشه به dashboard ریدایرکت می‌شود (`payment.component.ts:51`).
4. بک‌اند `RenewalResult` فقط `currentPrice` و `invoiceCode` برمی‌گرداند (`Backend/Application/Plan/Model/RenewalResult.cs`)؛ `result.moneyNeeds` در فرانتند همیشه `undefined` است → شاخه «نیاز به پرداخت» هرگز اجرا نمی‌شود (`renewal.component.ts:111`).
5. navigate به payment با invoice hard-code `"10"` (`renewal.component.ts:114`).
6. `Pay([FromBody] int value)` ولی فرانت `POST {value}` می‌فرستد → binding fail (`BillingController.cs:21`)؛ فرانت خروجی عددی pay را URL فرض می‌کند (`payment.component.ts:65`).
7. قالب `payment.component.html` فیلدهای `sum/discount/totalSum` را ожидار دارد که `InvoiceModel` بک‌اند هرگز نمی‌فرستد.
8. `GetBalance` فقط ردیف‌های `Completed` را جمع می‌زند (`WalletRepository.cs:90-100`) — با مدل «اعتبار Verifying» ناسازگار است و باید `Verifying` را هم بشمارد.
9. فاکتور فعلی خالص نیست: invoice به‌مقدار **کل قیمت** صادر می‌شود (`PlanApplication.cs:228`) و موجودی قبلی دست‌نخورده می‌ماند.
10. `CheckMoneyNeed` سمانتیک OldUser دارد: `money_need = estimate − balance`؛ OldUser با موجودی منفی مجاز به تمدید است (`WalletBusiness.cs:8-18`) — پایه فرمول payable.
11. `CheckUserServerBalance` درباره **ظرفیت سرورها** است نه موجودی کاربر (`ServerManagementService.cs:77-96`) — با قاعده آستانه اشتباه نشود.
12. `UserTypes` فلگ Admin ندارد؛ `Backend/Admin` فقط stub است → هرگونه تایید/رد در فاز ادمین.

## مدل داده هدف

### وضعیت تراکنش

`BalanceStatus` مقدار `Verifying = 4` می‌گیرد (بعد از `Pending, Completed, Failed, Canceled`):

```
Pending   → فاکتور صادر شده، رسیدی ثبت نشده (در موجودی شمرده نمی‌شود)
Verifying → رسید ثبت شده، منتظر بررسی ادمین (در موجودی شمرده می‌شود)
Completed → تایید شده (فاز ادمین)
Failed    → رد شده (فاز ادمین؛ اعتبار پس گرفته می‌شود)
Canceled  → تسویه از کیف پول (پول بیرونی وارد نشده)
```

`WalletRepository.GetBalance` جمع `Status in (Completed, Verifying)` می‌شود.

### جدول جدید `Invoice` (والد فاکتور + رسید)

| ستون | نوع | توضیح |
|---|---|---|
| `Code` | int, PK | از `InvoiceSequence` (موجود از P0) |
| `UserId` | int | صاحب فاکتور |
| `Kind` | tinyint | 1=TopUp, 2=Plan |
| `TotalPrice` | int | قیمت کامل (پلن) یا مبلغ شارژ |
| `WalletDeduction` | int | کسر کیف پول = `max(min(balance, estimate), 0)` در زمان صدور |
| `Payable` | int | `estimate − balance` (ممکن است از قیمت کامل بیشتر باشد اگر balance منفی باشد) |
| `Action` | nvarchar(200) | پارامترهای تمدید (الگوی فعلی `PlanApplication.cs:231`) |
| `Status` | tinyint | هم‌ارزش `BalanceStatus`؛ انتقال اتمیک روی Wallet و Invoice با هم |
| `ReceiptImage` / `ReceiptText` / `ReceiptAt` | varbinary(max) / nvarchar(1000) / datetime2 | رسید؛ check constraint: هر دو با هم non-null ممنوع (XOR کامل در app) |
| `Created` | datetime2 | |

اسکریپت: `Database/LocalDatabase/Invoice.sql` (عضو مجموعه‌ی fresh-install؛ بدون backfill — کدهای قدیمی بدون رکورد Invoice با نمایش فقط-ردیف‌ها handle می‌شوند).

### تنظیمات (`ManagementOptions` + `appsettings.json`)

- `PaymentCards`: لیست {BankName, CardNumber, HolderName} — نمایش در صفحه فاکتور
- آستانه از گروه صاحب کیف خوانده می‌شود (Docs/28 D4). `WalletDeactivationThreshold` روی تنظیمات دیگر خوانده نمی‌شود. `null` روی گروه = تور خاموش و کف خرید ۰.
- `ReceiptMaxBytes`: پیش‌فرض 2MB

## قرارداد API هدف (`BillingController`)

| Endpoint | شرح |
|---|---|
| `POST /api/billing/pay` `{value, target?}` | صدور فاکتور TopUp (کد فاکتور برمی‌گرداند)؛ bounds فعلی M15 حفظ |
| `GET /api/billing/get-invoice?code&target` | مدل کامل: code, kind, status, totalPrice, walletDeduction, payable, walletBalance, allowWallet, items[], cardInfo[], hasReceipt |
| `POST /api/billing/register-receipt` (multipart: code, target?, file XOR text) | ثبت رسید → `Verifying` → settlement (Plan: اجرای Renewal؛ TopUp: هیچ) |
| `POST /api/billing/settle-wallet` `{code, target?}` | فقط Plan با `allowWallet`؛ credit→Canceled + دبیت TotalPrice + اجرای Renewal |
| ~~`GET /api/billing/payment-callback`~~ | **حذف** |

همه با `LoadJobContext(target)` طبق قرارداد چنداکانت. منطق idempotent و atomic-check-and-set اصلاحات C5 (`GetByWalletCredit`، `WHERE Status=@from`) به مسیرهای جدید منتقل می‌شود.

## حسابداری مسیرها

فرض: `E`=قیمت پلن، `B`=موجودی (شامل Verifying):

| مسیر | رخداد | موجودی پس از |
|---|---|---|
| شارژ کیف پول (کارت‌به‌کارت) | credit `P` → Verifying | `B + P` |
| پلن، کیف پول کافی (`B≥E`) | دبیت `E` (Completed)؛ credit→Canceled | `B − E` |
| پلن، ناکافی (`0<B<E`) | credit `E−B` → Verifying؛ سپس دبیت `E` | `0` |
| پلن، موجودی منفی (OldUser) | credit `E−B` → Verifying؛ سپس دبیت `E` | `0` (بدهی در فاکتور تسویه شد) |
| رد تراکنش توسط ادمین (فاز بعد) | Verifying→Failed | کاهش به اندازه اعتبار (ممکن است منفی → قاعده آستانه) |

قاعده اجرایی مهم: مسیر اجرای Renewal در settlement اگر در زمان اجرا money-need>0 داشت (رقابت/خرید موازی) باید `UserException` بدهد، **نه** صدور فاکتور جدید.

## قاعده آستانه کیف پول (بک‌اند فقط)

- سرویس جدید `WalletThresholdService` (ثبت در `Application/ServiceFactory.cs`).
- کوئری گروهی: `sum(Amount*Direction) where Status in (Completed,Verifying) group by UserId having < @threshold`.
- زیر آستانه → غیرفعال‌سازی کاربر Radius در همه سرورها با پریمیتیو‌های موجود `IAccountRadiusSyncService` (idempotent طبق الگوی اصلاح H16: skip اگر قبلاً disabled)؛ بالای آستانه → فعال‌سازی مجدد. `Account.IsActive` دست نمی‌خورد. رکورد History برای هر تغییر.
- فراخوانی: JobInterval ساعتی + بعد از settlement های موفق (register-receipt / settle-wallet). اصلاح ساختاری H3 (هم‌پوشانی job) خودش P4 است.

## تغییرات فرانتند (خلاصه)

1. `BILLING_API_URL = '/billing'` در `app-api-url.ts`؛ هدایت هر دو سرویس پرداخت به آن.
2. مودال افزایش موجودی → `POST /billing/pay` → navigate به payment با کد واقعی.
3. `payment.component.ts`: رفع `isNumber` (تبدیل `+code` + `Number.isFinite`)؛ صفحه فاکتور جدید: اقلام، کسر کیف پول، قابل پرداخت، اطلاعات کارت؛ روش «کیف پول» فقط با `allowWallet` → `settle-wallet`؛ «کارت‌به‌کارت» با `payable>0` → فرم رسید (فایل XOR متن) → `register-receipt` (FormData) → پیام «ثبت شد / در انتظار تایید». حذف `window.location.href`.
4. `user-plan-info.ts`: `RenewalResult {currentPrice, moneyNeeds?, invoiceCode?}` + مدل واقعی `PaymentInvoice`.
5. `renewal.component.ts`: navigate با `result.invoiceCode`؛ حذف `console.log` (L4).
6. M25 (double-submit): دکمه‌های renewal / payment / payment-modal / register / login در حین درخواست disable.
7. کلیدهای ترجمه فارسی جدید.

## تست و اعتبارسنجی

- xUnit (الگوی Mock موجود): XOR و مالکیت و idempotency رسید، اجرای یک‌بار Renewal، تسویه کیف پول مرزی، payable منفی-balance، رفتار آستانه (زیر/بالا/خاموش).
- `dotnet build` + `dotnet test` + `cd Frontend && yarn build` سبز.
- سناریوی دستی dev: شارژ (مودال → فاکتور → رسید → موجودی بالا)؛ تمدید ناکافی (فاکتور با کسر → رسید → پلن فعال)؛ تمدید کافی (تایید کیف پول → پلن فعال)؛ رفرش صفحه فاکتور.

## خارج از دامنه P2 (فازهای بعد)

- پنل ادمین: صفحات و endpoint های تایید/رد، کسر در رد (`Verifying→Failed`)، تکمیل (`Verifying→Completed`). — **انجام شد** در فاز بررسی رسید (بند آخر همین فایل).
- OCR رسید با Tesseract (لوکال؛ فقط ارقام مبلغ/کد رهگیری ارزش استخراج دارد).
- ادغام درگاه پرداخت آنلاین.
- آیتم‌های ممیزی خارج از پرداخت: H10/H11 (احراز هویت فرانتند)، H13، H14.

## ریسک‌های پذیرفته‌شده

- تا قبل از فاز ادمین، رسید جعلی اعتبار دائمی دارد (مدل اعتمادِ طرح صاحب محصول؛ قاعده آستانه پادزهر عملیاتی آن است). — از فاز بررسی رسید: با رد ادمین، اعتبار پس گرفته می‌شود و خریدِ مربوطه باطل می‌شود.
- OldUser های با مانده منفی، به‌محض فعال‌شدن تنظیم آستانه، غیرفعال می‌شوند — تنظیم باید آگاهانه روشن شود.
- `Docs/08-portal-api.md` و `Docs/09-database.md` بعد از پیاده‌سازی این فاز باید به‌روز شوند.

## ثبت پیاده‌سازی (۱۴۰۵/۰۷)

فاز P2 پیاده‌سازی و تست شد. تصمیم‌های قطعی جلسه که بر این سند حاکم شدند + انحراف‌های کوچک:

1. **خالص‌سازی تأیید شد**: `WalletDeduction = max(min(B, E), 0)`، `Payable = E − B` (با B>E منفی می‌شود؛ با B منفی از E بیشتر). پس از تسویه ناکافی (رسید)، موجودی = 0.
2. **صدور فاکتور جدید، فاکتورهای `Pending` قبلی همان اکانت را `Canceled` می‌کند** (رفتار قبلی سیستم حفظ شد)؛ wallet rows وابسته به آن فاکتورها هم Canceled می‌شوند. فاکتورهای `Verifying` هرگز Canceled نمی‌شوند.
3. **`Action` به `Invoice.Action nvarchar(400)` منتقل شد**؛ نوشتن `Wallet.Action` (ستون `VARCHAR(16)`) متوقف شد (رفع باگ truncation نام‌های بلند).
4. **شاخه مرده M9** (`RenewalRepository.GetNotPaid`) و منطق consolidation قدیمی `GenerateInvoice` حذف شدند. `GetByWalletCredit` به‌عنوان idempotency check در مسیر رسید حفظ شد.
5. **بدون migration/backfill** — سیستم اجرایی نیست؛ اسکریپت `Invoice.sql` عضو مجموعه‌ی fresh-install است و تست‌ها آن را خودکار اجرا می‌کنند.
6. **آستانه کیف پول**: آستانهٔ گروه صاحب کیف — `UserGroup.Threshold: int?` (از Docs/28 D4؛ کلید قدیمی `ManagementOptions.WalletDeactivationThreshold` حذف شد) — `null` = خاموش؛ اگر تنظیم شود باید **≤ 0** باشد (`CK_UserGroup_Threshold`). غیرفعال‌سازی/فعال‌سازی مجدد فقط کانفیگ‌ها در همه سرورهای Radius (`DeactivateUsers`/`ActivateUsers` جدید)؛ `Account.IsActive` دست نمی‌خورد. state قبلی قاعده از History خوانده می‌شود (`Title = «آستانه کیف پول»`، آخرین رخداد per-account). فراخوانی: انتهای `JobInterval.Execute` (یک اسکن: `IWalletRepository.GetUserGroupSweep`) + بعد از هر settlement موفق (await، بدون fire-and-forget؛ `Evaluate` فقط برای کاربر پنلِ فعال — Docs/28 D4).
   - **ارزیابی رویدادیِ per-payer (۱۴۰۵/۰۹/۱۱ — R1–R3 + O1)**: دو ورودی: `CheckAndApply()` (تور ساعتی، معنای قبل حفظ می‌شود: فقط گذارها — کاربری که آخرین ردیف «آستانه کیف پول»اش از قبل `deactivated` است دوباره فرمان نمی‌گیرد؛ یک خواندن batch از `GetVisibleByUsers(to_deactivate ∪ to_activate)`) و `Evaluate(user_id)` جدید (بعد از هر رخداد مالی همان کاربر: **همیشه اعمال می‌کند**، بدون skip؛ History فقط وقتی گذارِ ثبت‌شده عوض شود). `Evaluate` از `GetBalance(user_id)` و `IHistoryRepository.GetLastByTitle(user_id, title)` جدید (seek روی `IX_History_Title_Target`، نه group-by کل جدول) می‌خواند و فقط اکانت‌های `Active` را لمس می‌کند.
   - **۵ نقطه‌ی فراخوانی، همه داخل `IAccountSettlementGate.RunExclusively(payer)` و بعد از عملیات وابسته (R2)**: `ReceiptReviewApplication.ApproveCore`/`RejectCore` → `Evaluate(invoice.UserId)`؛ `BillingApplication.SettleWalletCore` → `Evaluate(invoice.UserId)`؛ `BillingApplication.RegisterReceipt` برای **هر دو** `Kind` (TopUp و Plan) قفل را می‌گیرد و `Evaluate` در `finally` بعد از `RunRenewalAfterReceipt` اجرا می‌شود (شکست فعال‌سازی پلن هم ارزیابی را می‌گیرد؛ `UserException` همچنان منتشر می‌شود)؛ `WalletApplication.Adjust` — `ApplyAfterCommit` (null-guarded) و `Evaluate(target.Id)` داخل `RunExclusively` بعد از `SaveAdjustment` (ردیف History مالی مثل قبل بعد از gate).
   - **فرمان Radius best-effort (R3)**: `RadiusBestEffort` تا `MaxAttempts = 3` با فاصله‌ی `RetryDelay = 2s` (فقط روی exception؛ adapterها idempotent‌اند و retry به همه‌ی سرورها دوباره می‌فرستد) → بعد از شکست نهایی `Log.Error("[wallet-threshold] Radius sync failed after {Attempts} attempts; the hourly run retries: …")` و **History نوشته نمی‌شود** تا تور ساعتی (که به نبودِ ردیف state کلید می‌زند) دوباره بفرستد. هرگز به‌صورت خطای رد/تراکنش به ادمین/کاربر برنمی‌گردد. ثابت‌ها hard-coded هستند؛ تأخیر از `TimeProvider` ثبت‌شده در DI می‌آید (بدون کلید کانفیگ).
   - **O1**: `Task.WhenAll` بلوک موازی `JobInterval` داخل try/catch است (`Log.Error`؛ `Task.WhenAll` منتظر همه‌ی شاخه‌ها می‌ماند) و `RunWalletThresholdRule` مثل همیشه بعدش اجرا می‌شود — شکست یک job موازی قاعده را گرسنه نمی‌کند.
   - **خارج از دامنه (پذیرفته‌شده):** R4 مسیرهای مدیریتی (روشن‌کردنِ مدیریتیِ اکانتِ کاربرِ زیرآستانه بدون خرید ردشده تا رخداد مالی بعدی همان کاربر روشن می‌ماند؛ `Evaluate` با «همیشه اعمال» در رخداد بعدی خاموشش می‌کند)؛ R5 عبور از آستانه در تسویه فقط برای `OldUser` (`Evaluate` همان لحظه خاموش می‌کند ولی خرید رد نمی‌شود)؛ R6 هشدار داشبورد.
7. **مسیر عمومی `Renewal` همیشه فاکتور صادر می‌کند** (شاخه اجرای فوری موجودی-کافی حذف شد)؛ اجرای تمدید فقط از settlement (رسید یا تسویه کیف پول) انجام می‌شود و اگر در زمان اجرا money-need>0 داشت `UserException` می‌دهد (نه صدور فاکتور جدید). `RenewalResult {CurrentPrice, InvoiceCode}` — `MoneyNeeds` اضافه نشد.
8. **دبیت تمدید `InvoiceCode` می‌گیرد** (پارامتر جدید `invoice_code` روی `Renewal(int, int?, string, int?)`) تا trace فاکتور→دبیت حفظ شود.
9. **شکست renewal پس از ثبت رسید**: status revert نمی‌شود؛ پیام دوستانه به کاربر؛ اعتبار Verifying می‌ماند و مسیر بازیابی، صدور فاکتور جدید است (خالص‌سازی شامل همان اعتبار). فقط `settle-wallet` در صورت شکست renewal به `Pending` برمی‌گردد (پول بیرونی درگیر نیست).
10. **`allowWallet` لحظه‌ای محاسبه می‌شود**: `Kind==Plan && Status==Pending && walletBalance >= TotalPrice` (Payable لحظه‌ای ملاک نیست).

### انحراف‌های کوچک از سند

- جدول `Invoice` ستون **`Title NVARCHAR(127)** دارد (سند ستون Description نداشت)؛ برای رندر items[] و توضیح wallet rows استفاده می‌شود.
- Whitelist تصویر رسید: پسوند `jpg/jpeg/png/webp` + content-type `image/jpeg|png|webp` + سقف `ReceiptMaxBytes` (پیش‌فرض 2MB؛ سقف درخواست endpoint مولتی‌پارت 3MB برای سربار فرم).
- `GetInvoice` برای کد ناموجود/بدون مالکیت `UserException` می‌دهد (به‌جای `null`)؛ ملکیت با join روی `JobContext.Target` چک می‌شود.
- `GetBalance` به `Status IN (Completed, Verifying)` تغییر کرد و `GetUserIdsBelowThreshold` + `GenerateNewInvoiceCode` + CAS های `Invoice` در `IInvoiceRepository` (repo جدید) قرار گرفتند؛ اعضای مرده (`GetNotPaid`، `CompleteInvoice`، `GetInvoice(int)` روی wallet) حذف شدند.
- فرانتند: بودجه‌ی bundle در `angular.json` از 1MB به 3MB (هشدار 2MB) اصلاح شد — باندل 1.88MB از قبل عبور می‌کرد و خطای budget پیش‌گیرانه بود.

### فایل‌های کلیدی پیاده‌سازی

- DB: `Database/LocalDatabase/Invoice.sql`؛ تست: `Backend/Tests/Data/Sql/BillingP2/add-data.sql`
- Domain: `BalanceStatus` (+Verifying)، `InvoiceKind`، `InvoiceEntity`، `IInvoiceRepository`، `IWalletRepository`، `IAccountRadiusSyncService.ActivateUsers`
- Infra: `InvoiceRepository`، `WalletThresholdService` (Application/Management)، `AccountRadiusSyncUserManagerService.ActivateUser`
- App: `BillingApplication` (بازنویسی کامل)، `PlanApplication` (بازآرایی)، `ManagementOptions` (+PaymentCards/ReceiptMaxBytes؛ `WalletDeactivationThreshold` بعداً در Docs/28 حذف شد)
- Portal: `BillingController` (`pay`، `get-invoice`، `register-receipt` مولتی‌پارت، `settle-wallet`)
- Frontend: `app-api-url.ts`، `payment.component.*`، `payment-service.ts`، `payment-modal.*`، `renewal.component.*`، `user-plan-info.ts`، `texts/payment.json`

## فاز بررسی رسید (IDEAS 6) — ثبت تصمیمات و پیاده‌سازی (۱۴۰۵/۰۹)

> **English summary**: The admin receipt review landed: a receipt queue with the stored image, approve and reject, and a two-phase debt cascade. Rejecting a receipt removes its credit and revokes the newest purchase debit rows until the strict balance covers the shortfall below the threshold, blocking their VPN accounts on the dataplane; an approval — or any other real-money credit — restores the revoked purchases oldest-first and unblocks the accounts. Decisions D1–D13, the counted-row rule, the API, edge cases and open items are recorded below. Implemented and tested 1405/09; the HTTP scenario runs the whole cascade against the User-Manager test router.

### وضعیت‌های جدید

| مقدار | معنی |
|---|---|
| `BalanceStatus.Rejected = 5` | **فقط** روی ردیف دبیتِ خرید پلن: خریدی که آبشار بدهی باطل کرده. در موجودی **همچنان شمرده می‌شود** (D1) و با رسیدن پول واقعی به `Completed` برمی‌گردد. هرگز روی ردیف اعتبار نوشته نمی‌شود. |
| `VpnAccountStatus.Blocked = 3` | وضعیت سیستمیِ اکانت پس از رد رسید (D4): رکورد `Renewal` دست‌نخورده می‌ماند، تمدید/خرید جدید با «ابتدا بدهی را تسویه کنید!» رد می‌شود، دانلود کانفیگ همان پیام را می‌دهد و فقط آبشار آن را می‌گذارد یا برمی‌دارد (`set-account-status` آن را می‌پذیرد نمی‌کند). |

### قاعده‌ی ردیف‌های شمرده‌شده (note 4)

یک قطعه SQL (`WalletRepository.CountedRowSql`) مبنای `GetBalance`، `GetBalances` و `GetUserIdsBelowThreshold` است و در `WalletRepositoryMoq.CountedBalance` آینه شده:

```
Status in (Completed, Rejected)
or (Status = Verifying and @include_verifying = 1
    and not exists (select 1 from Wallet r where r.UserId = w.UserId and r.Status = Rejected))
```

- ردیف‌های `Completed` و `Rejected` همیشه می‌شمارند (رد خرید پول برنمی‌گرداند — D1).
- ردیف `Verifying` فقط تا وقتی می‌شمارد که کاربر **هیچ خریدِ باطل‌شده‌ای نداشته باشد**؛ با اولین رد، همه‌ی رسیدهای بررسی‌نشده‌ی همان پرداخت‌کننده از موجودی خارج می‌شوند و تا بررسی مدیر می‌مانند (D7). این قاعده در هر ۳ مصرف‌کننده‌ی موجودی (`IssuePlanInvoice` netting، `AllowWallet`، `SettleWalletCore`، `CheckMoneyNeed`) از طریق `GetBalance` اعمال می‌شود.
- **موجودی سخت‌گیرانه** (`GetBalance(user_id, include_verifying: false)` = `Completed + Rejected`) مبنای محاسبه‌ی کسری در آبشار است؛ وگرنه اعتبارهای `Verifying` که بعد از رد از شمارش خارج می‌شوند کسری را کوچک‌تر نشان می‌دادند و کمتر از حد باطل می‌شد.
- ایندکس `IX_Wallet_UserId_Status (UserId, Status) INCLUDE (Amount, Direction)` در `Indexes.sql` (idempotent) پشتیبان aggregate است.

### تصمیمات (D1–D13)

| # | موضوع | تصمیم |
|---|---|---|
| D1 | رد رسید | اعتبار `Verifying → Failed`؛ **پول برنمی‌گردد**. اگر موجودی سخت‌گیرانه زیر آستانه برود، خریدهای `Completed` از **جدیدترین** باطل می‌شوند تا مجموع کسری را بپوشانند؛ خریدِ مرزی **کامل** باطل می‌شود (نه نسبتی). |
| D2 | ترتیب | رد: جدیدترین اول. بازگرداندن: قدیمی‌ترین اول؛ جدیدترین‌هایی که مجموعشان کسری را می‌پوشاند ردشده می‌مانند (`k` = کوچک‌ترین عددی که Σᵢ₌₁..ᵏ ≥ A′). |
| D3 | دامنه | فقط ردیف دبیتِ خرید (`Renewal.WalletDebit`) و `VpnAccount.Status` تغییر می‌کنند؛ `Renewal` (زمان/ترافیک/تاریخ انقضا) هرگز دست نمی‌خورد. |
| D4 | مسدودسازی | `Blocked` **فقط** جای `Active` را می‌گیرد (Suspended/Deactivated وضعیت خود را نگه می‌دارند) و فقط آبشار آن را می‌گذارد/برمی‌دارد؛ `set-account-status` با `Blocked` رد می‌شود و `Active` روی اکانتی با خریدِ ردشده رد می‌شود. فقط غیرفعال‌سازی روی سرور VPN (بدون تغییر counter/انقضا). |
| D5 | رفع مسدودی | اکانت وقتی از `Blocked` خارج می‌شود که **هیچ خریدِ ردشده‌ای** (از هر پرداخت‌کننده‌ای) نداشته باشد؛ فاکتور `Pending` هرگز مانع نیست. |
| D6 | بازگرداندن | تایید رسید و **هر اعتبار واقعی** (`WalletApplication.Adjust` اعتباری) همان بازگرداندن قدیمی‌اول را اجرا می‌کنند؛ دبیت هرگز. |
| D7 | رسیدهای دیگر | آبشار هرگز رسید دیگری را رد نمی‌کند؛ آن‌ها `Verifying` می‌مانند و از موجودی خارج‌اند (note 4). |
| D8 | صف رسید | فقط فاکتورهای `ReceiptAt IS NOT NULL`، قدیمی‌اول، صفحه‌بندی سمت سرور (20)، تصویر در ردیف نمی‌آید (`HasImage`). `PlanNotDelivered` = رسید پلن بدون renewal پرداخت‌شده توسط آن. **(اصلاح ۲۰۲۶-۱۲-۰۴)** همان قاعده به همهٔ خواندن‌های معمولی فاکتور سرریز کرد: `GetByCode`/`GetByCodeOwner`/`GetPendingByUser` ستون‌های `ReceiptImage`/`ReceiptText` را select نمی‌کنند (لیست ستون صریح)، `HasReceipt` از `ReceiptAt` مشتق می‌شود و بایت‌ها فقط از `receipt-image` سرو می‌شوند. || D9 | اطلاع‌رسانی | رد: social-first با fallback ایمیل (Docs/21 D5)، best-effort. تایید: هیچ پیامی (D13). |
| D10 | تایید | فقط `Verifying → Completed` روی فاکتور و ردیف اعتبار؛ renewal دوباره اجرا نمی‌شود (اگر خرید با شکست مواجه شده بود، راه بازیابی فاکتور جدید است). |
| D11 | بن خرید | تا وقتی موجودی شمرده‌شده < آستانهٔ گروه صاحب کیف (`UserGroup.Threshold ?? 0` — از Docs/28؛ قبلاً `WalletDeactivationThreshold ?? 0`): بدون `Renewal` و بدون `NewAccount`؛ شارژ آزاد؛ `Estimate` دروازه ندارد. **تایید شد (۱۴۰۵/۰۹/۱۰):** منع برای همه‌ی کاربران زیر آستانه است، نه فقط کاربران دارای خرید ردشده. |
| D12 | ثبت | History پرداخت‌کننده («رسید تایید شد.» / «رسید رد شد.» با `Price`، «N خرید به علت بدهی باطل شد.») + یک ردیف به‌ازای هر اکانت مسدود/بازشده (Target = صاحب اکانت، `VpnAccountId`). |
| D13 | کانال تایید | تایید فقط ردیف History است — بدون ایمیل و بدون پیام social. |

### دو فاز بودن آبشار (`IDebtCascadeService`)

مرحله‌ی repository (`BlockForDebt` / `RestoreForCredit`) **داخل تراکنش بازِ فراخواننده** اجرا می‌شود (DbContext scoped به تراکنش می‌چسبد)؛ سنکرون Radius و History **بعد از commit** در `ApplyAfterCommit` و هر گام best-effort (`Log.Error`) — sweep ساعتی (`DeactivateInvalidRadiusUsers` فقط `Active` را معتبر می‌داند) شکست سنکرون را جبران می‌کند و هرگز دوباره فعال نمی‌کند. حرکت‌های وضعیت CAS هستند: `WalletRepository.SetRowsStatus/SetInvoiceRowsStatus`، `InvoiceRepository.TransitionStatus`، `VpnAccountRepository.SetStatusFrom(from → to)`. هر بررسی رسید زیر `IAccountSettlementGate.RunExclusively(payer)` سریال شده است.

### API (ادمین؛ `ServiceFactory.AdminPolicy`)

| Endpoint | شرح |
|---|---|
| `GET /api/billing/receipts?status=&page=` | صف رسید؛ `status` = مقدار `BalanceStatus` (پیش‌فرض `4` = بررسی‌نشده) یا `all`؛ هر ردیف `balance` شمرده‌شده‌ی پرداخت‌کننده را هم دارد (`GetBalances` گروهی). |
| `GET /api/billing/receipt-image?code=` | بایت‌های تصویر با content-type استخراج‌شده از magic bytes (`ReceiptImage.Sniff`: JPEG/PNG/WEBP، وگرنه `application/octet-stream`). |
| `POST /api/billing/approve-receipt` `{code}` | D10 + بازگرداندن (D6) + آستانه. پیام «رسید تایید شد.» |
| `POST /api/billing/reject-receipt` `{code}` | D1 + D9 + آستانه. پیام «رسید رد شد.» + تعداد خریدهای باطل‌شده و اکانت‌های مسدودشده. |

خطاها (فارسی برای کاربر، انگلیسی در detail): فاکتور ناموجود؛ «برای این فاکتور رسیدی ثبت نشده است!»؛ «این رسید قبلاً بررسی شده است!» (دو بار تایید، رد بعد از تایید، و باخت رقابت CAS)؛ صف/تصویر/بررسی برای غیر ادمین 403.

### تغییرات همراه

- `UserManagementApplication.SetStatus`: غیرفعال‌سازی پنل فقط `Active → Deactivated` را آبشار می‌کند و فعال‌سازی فقط `Deactivated → Active` — Suspended/Blocked دست‌نخورده می‌مانند (باگ قبلی: همه‌ی اکانت‌ها Deactivated و برگشت به Active می‌شدند) و اکانتی که خرید ردشده دارد در فعال‌سازی رد می‌شود. سنکرون فوری Radius فقط اکانت‌های تغییرکرده را می‌گیرد.
- `JobInterval`: اکانت‌های `Blocked` از لیست مانیتورینگ (هشدار پایان/ترک سرویس) خارج شدند — `WalletThresholdService` از قبل فقط `Active` را لمس می‌کند.
- متن‌های وضعیت: `management.wallet.status.Rejected`، `management.users.status.blocked`؛ دکمه‌ی toggle در `/users` برای `Blocked` غیرفعال است.

### فایل‌های کلیدی

- Domain: `BalanceStatus` (+Rejected)، `VpnAccountStatus` (+Blocked)، `PurchaseDebitRow`، `ReceiptRowModel`، `ReceiptSearchFilter`، `ReceiptRejectedNotice`؛ `IWalletRepository` (`GetBalance(include_verifying)`، `GetBalances`، `SetInvoiceRowsStatus`، `SetRowsStatus`)، `IRenewalRepository` (`GetPurchasesByDebitStatus`، `GetAccountIdsWithRejectedPurchase`)، `IInvoiceRepository` (`Search`، `GetReceiptImage`)، `IVpnAccountRepository.SetStatusFrom`، `ISocialMediaService.ReceiptRejected`، `IEmailService.SendReceiptRejected`
- Infra: `WalletRepository`، `RenewalRepository`، `InvoiceRepository`، `VpnAccountRepository`؛ `Database/LocalDatabase/Indexes.sql`
- App: `DebtCascadeService`، `ReceiptReviewApplication`، `ReceiptImage`، `WalletApplication.Adjust`، `PlanApplication.EnsureAboveThreshold` + گارد `Blocked`، `VpnApplication.GetActiveAccount`، `UserManagementApplication`، `JobInterval`
- OutSource: `TelegramMediaService.ReceiptRejected`، `EmailService.SendReceiptRejected` + قالب‌های `ReceiptRejected.{html,txt}`
- Portal: `BillingController` (`receipts`، `receipt-image`، `approve-receipt`، `reject-receipt`)
- Frontend: `management/receipts/*` (مسیر lazy `/receipts` با `adminGuard`، لینک نوار)، `@models/data-model/receipt.ts`، `users.component.*`، `texts/management.json`، `texts/global.json`

### موارد مرزی

- کاربر با موجودی منفی **بدون** خرید ردشده، با D11 دیگر نمی‌تواند مستقیم تمدید/خرید کند (قبلاً netting منفی مجاز بود) — اول شارژ می‌کند.
- آستانهٔ منفی (`UserGroup.Threshold < 0`؛ از Docs/28): آستانه همان مقدار است؛ `null` = کف صفر. اگر مجموع خریدهای `Completed` کسری را نپوشاند، بقیه‌ی کسری به قاعده‌ی آستانه واگذار می‌شود. کسری برای هر وضعیت پنلی از همان گروه خوانده می‌شود (`IGroupThreshold.PurchaseFloor(user_id)`).
- اکانتی که در حین غیرفعال‌بودن پنل، خریدش باطل شده (`Deactivated`، نه `Blocked`) با تسویه بدهی `Active` نمی‌شود (آبشار فقط `Blocked` را باز می‌کند)؛ بعد از تسویه، فعال‌سازی پنل یا `set-account-status = Active` آن را باز می‌کند.
- `/users`: toggle برای `Blocked` غیرفعال؛ تغییر وضعیت به `Blocked` از سمت سرور هم رد می‌شود.

### موارد باز

- تراکنش‌های ثبت‌شده‌ی `SetStatus` پنل (ذخیره‌ی کاربر + تغییر اکانت‌ها) در یک تراکنش نیستند (رفتار قبلی، خارج از دامنه).
- `Select`های CoreUI در صفحات wallet/users از `cFormControl` استفاده می‌کنند که فقط `input/textarea` را match می‌کند (`FormSelectDirective`/`cSelect` درست است؛ صفحه‌ی receipts از آن استفاده می‌کند).
