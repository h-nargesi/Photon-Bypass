# 34 — انتخاب پلن/قلمرو در فرم تمدید + اصلاحات جریان فاکتور و پرداخت

> **English summary**: The renewal form's plan picker (idea 1, slice 2) plus the flow audit fixes. `GET /api/plan/plans` lists the pricing group's active plans for a realm with their axis bounds (`PricingPlanChoice` grew the six bound columns; a null pair is an open axis — the calculator decides it). The form renders realms and plans as cards (`ChoiceCardsComponent`); a stale renewal picks realm then plan, a normal renewal only the plan, a first purchase realm then plan. The axis menus (days/traffic/users) derive from the chosen plan's bounds — multiples of the base up to the ceiling, disabled and calculator-valued when open — and the request carries only the constrained axes. Estimate was reworked to price exactly like the purchase: the stale re-picked realm, the live plan state (`State*`), the account-less first-purchase path, and realm selectability at issue time. Flow-audit fixes: a wallet-settled invoice now ends `Completed` (was stuck `Canceled`), a top-up no longer cancels a pending plan invoice, a payable above the total shows its debt line, and a realm sent on a non-stale renewal is dropped (settlement ignores it there too). A 2026-12-06 audit fix (A10): the first error on the renewal form no longer locks the submit button — API errors travel as `next(null)` through the HTTP layer, so `finishPurchase` guards the null result (re-arms `submitting`) and a failed estimate shows `--` without killing the quote stream. Deferred: receipt-amount reconciliation, pending-invoice expiry, slice-3 remainder (the bandwidth axis UI closed with Docs/36).

تاریخ: ۱۴۰۵/۰۹/۱۳ (2026-12-04). پیاده‌سازی در همین release.

Finance Phase 2 supersedes the earlier one-open-invoice and receipt-submission rules. A new issue cancels unpaid invoices, a receipt in review prevents a new issue, and submitted evidence leaves the balance and grant unchanged. See [Docs/57](57-finance-phase2-receipts-and-blocking.md).

## گشودن شکاف بخش ۲

پیش از این سند (Docs/30 §«باقی‌ماندهٔ بخش ۲»): درخواست‌ها `PlanId?` اختیاری داشتند ولی endpoint فهرست پلن و picker فرم نبود — با دو پلن فعال در یک گروه خرید با «پلن خرید مشخص نشده است!» رد می‌شد و راه‌حل عملیاتی «هر گروه فقط یک پلن فعال» بود. این سند آن شکاف را می‌بندد؛ CRUD ادمین پلن هم به‌موازات همین کار روی develop پیاده شد (Docs/33 — پایین).

## بازبینی جریان (تمدید → صدور فاکتور → پرداخت)

یافته‌های پیش از پیاده‌سازی — ردیف‌های ۱ تا ۸ + کپ گزینه‌ها (۹) در همین تغییر و A10 (بازبینی ۲۰۲۶-۱۲-۰۶) تعمیر شدند:

| # | یافته | تعمیر |
|---|---|---|
| A1 | تسویه از کیف پول فاکتور را «Canceled» رها می‌کرد (مسیر رسید در Approve می‌گذاشت Completed) | `SettleWalletCore` بعد از موفقیت `Canceled→Completed` می‌گذارد؛ best-effort، خطا فقط Log |
| A2 | estimate اکانت stale با realm قدیمی قیمت می‌زد (کنترلر `RealmId` را نمی‌فرستاد) | `Estimate` مثل خود تمدید با realm دوباره‌انتخاب‌شده نقل‌قول می‌زند |
| A3 | خرید اول estimate زنده نداشت (POST بدون `AccountId` → 400) | شاخهٔ بدون اکانت: همان مسیر نقل‌قول `NewAccount` با realm + پلن |
| A4 | صدور تمدید stale انتخاب‌پذیری realm را چک نمی‌کرد (پول می‌رسید، تحویل نمی‌شد) | `EffectiveRenewalRealm` در issue (و estimate) `EnsureRealmSelectable` صدا می‌زند |
| A5 | realm روی تمدید غیر-stale پذیرفته می‌شد: نقل‌قول برای realm X، تحویل روی realm Y | realm غیر-stale در نقل‌قول و action دور ریخته می‌شود (مثل تسویه) + Log |
| A6 | شارژ کیف (top-up) فاکتور معلقِ پلن را لغو می‌کرد | `CancelPreviousPending(user, kind?)`: top-up فقط top-upهای معلق را لغو می‌کند؛ صدور پلن همچنان همهٔ معلق‌ها را |
| A7 | estimate با `state: null` نقل‌قول می‌زد در حالی که تمدید state واقعی می‌دهد | estimate همان `GetPlanState` را می‌دهد (قیمت «روز مؤثر» دوباره صادق است) |
| A8 | بدهی در «قابل پرداخت» بی‌توضیح بود (payable = قیمت + بدهی) | آیتم «تسویه بدهی قبلی» وقتی `Payable > TotalPrice` |
| A9 | سقف ترافیک پلن در DB بی‌کران ولی محور `Gigabytes` در wire عدد صحیح ≤ 32767 | فرم گزینه‌ها را به 32767 کپ می‌کند (پایین: CHECK در DB) |
| A10 | (۲۰۲۶-۱۲-۰۶) اولین خطای ثبت، دکمهٔ تایید فرم تمدید را برای همیشه قفل می‌کرد: لایهٔ HTTP خطا را به نتیجهٔ عادی تبدیل می‌کند (`HttpClientHandler.errorHandler` → `of(result)` و `postData` → `data ?? null`)، پس `error:` کامپوننت هرگز fire نمی‌شود و `finishPurchase(null)` روی `result.payer` می‌شکست — داخل متد async → rejected promise بی‌صدا و `submitting = true` می‌ماند؛ در مسیر estimate هم `printMoney(cost.price)` روی `cost = null` استریم نقل‌قول را می‌کشت | گارد null در ابتدای `finishPurchase` (reset `submitting` و return) + نمایش `--` در estimate خط‌خورده؛ اسپک‌های مسیر خطا (رد ۴۰۰ renewal/new-account + زنده‌ماندن استریم estimate) در `renewal.component.spec.ts` |

صحت‌سنجی‌شده و عمداً دست‌نخورده: اجرای تمدید همان لحظهٔ ثبت رسید + آبشار بدهی در Reject (Docs/15)، raceهای RegisterReceipt/SettleWallet (transitionهای rowcount-guarded + `AccountSettlementGate`)، گارد D11 فقط روی صدور نه برآورد، قانون ردیف‌شمارش کیف (Verifying می‌شمارد تا ردِ خرید نباشد). به‌علاوه: `UPDATE` مردهٔ wallet در `CancelPreviousPending` حذف شد (ردیف wallet هیچ‌وقت Pending نمی‌گیرد).

## تصمیم‌ها

| # | تصمیم |
|---|---|
| D1 | **`GET /api/plan/plans`** (`PlanController.GetPlans`): با `accountId` realm پیش‌فرض realm خودِ اکانت است (`realmId?` دوباره‌انتخاب stale را می‌گیرد)؛ بدون اکانت `realmId` الزامی و `target?` مالک on-behalf است. پاسخ `PlanChoiceModel`: هویت + شش کرانهٔ محور (ترافیک بایت روی wire — فرم با `bytesToGigabytes` تبدیل می‌کند). actor از `ResolvePayingActor` — همان معنای گروهِ خود خرید (ادمین → گروه هدف). |
| D2 | `PricingPlanChoice` (Domain) شش ستون کرانه را از `GetForPurchase` می‌گیرد (بدون ستون اسکریپت، همچنان یک کوئری)؛ moq آینه. |
| D3 | **`Estimate` دوباره‌نویسی شد** تا دقیقاً مثل خرید قیمت بزند: `state` زنده، realm مؤثر (`stale ? دوباره‌انتخاب : realm اکانت`؛ realm روی غیر-stale دور ریخته می‌شود + Log)، `EnsureRealmSelectable` وقتی realm فرستاده شده، و شاخهٔ بدون اکانت (خرید اول). `RenewalRequest` (Portal) فیلد `Target?` گرفت (فقط estimate بدون اکانت). امضای application: `Estimate(account_id?, realm_id?, target?, users, days, gigabytes, bandwidth?, plan_id?)`. |
| D4 | فاکتور تسویه‌شده از کیف پول بعد از موفقیت `Completed` می‌شود — best-effort؛ پول و پلن تحویل شده‌اند، وضعیت فقط حسابرسی است. |
| D5 | `CancelPreviousPending(user_id, kind = null)`: top-up فقط معلق‌های خودش را لغو می‌کند؛ صدور پلن همهٔ معلق‌ها را (قصدِ جدیدِ خرید برنده است). جریان «موجودی کم است، اول شارژ کن» فاکتور خرید را نمی‌کشد. |
| D6 | `GetInvoice` وقتی `Payable > TotalPrice` آیتم «تسویه بدهی قبلی» (= `Payable − TotalPrice`) کنار «کسر کیف پول» اضافه می‌کند — snapshot-true، بدون خواندن موجودی زنده. |
| D7 | **کارت‌ها**: کامپوننت عمومی `ChoiceCardsComponent` (`@components/choice-cards`) — realms و پلن‌ها هر دو. کارت realm فقط `Title` (Docs/24 D6) و غیرفعال وقتی `!IsSelectable`؛ کارت پلن: عنوان + توضیح + سطرهای بازهٔ محورها (`printTraffic` برای ترافیک؛ محور باز «طبق پلن»). |
| D8 | **جریان فرم**: تمدید معمولی فقط پلن (برای realm اکانت، بدون UI realm)؛ تمدید stale اول کارت realm بعد پلن‌های همان realm (`?accountId&realmId`)؛ خرید اول کارت realm بعد پلن (`?realmId`). گروه تک‌پلن خودکار preselect می‌شود (قاعدهٔ null-plan، Docs/29) و `planId` به‌هرحال فرستاده می‌شود. |
| D9 | **منوی محورها از پلن**: محور مقید (هر دو کرانه پر) → select فعال با گزینه‌های مضرب پایه تا سقف (ترافیک به GB، کپ 32767)؛ مقدار پیش‌فرض = مقدار فعلی اکانت (plan-info) اگر در گزینه‌ها باشد وگرنه پایه. محور باز → select غیرفعال، مقدار ارسال نمی‌شود، و بعد از هر estimate مقدار محاسبه‌شده را نشان می‌دهد (قبلش راهنمای «بدون محدودیت (طبق پلن)»). گارد ثبت: پلن انتخاب‌شده + همهٔ محورهای مقید دارای مقدار. `RenewalRequest.days/gigabytes/simultaneousUserCount` در فرانت اختیاری شدند و payload بدون کلیدهای undefined ساخته می‌شود. |
| D10 | پهنای‌باند همچنان UI ندارد؛ پلنِ مقید به bandwidth از فرم قابل خرید نیست (رد در estimate با پیام موجود) — باز تا محور UI بگیرد. |

> **Amended by [Docs/50](50-sequential-renewal.md) D12 — implemented 2026-12-23:** D3's "live `state`" input of the estimate went away with the `State*` calculator inputs; the estimate stays priced exactly like the purchase with the remaining inputs.

## تست‌ها

- **unit (backend)**: `PlanApplicationTest.Plans_*` (کرانه‌ها روی wire، فیلتر realm اکانت/دوباره‌انتخاب، شاخهٔ بدون اکانت، 403 وابسته)، `Estimate_StaleAccount_UsesTheRepickedRealm`، `Estimate_NonStaleAccount_DropsTheSentRealm`، `Estimate_WithoutAccount_QuotesTheNewAccountPath`، `Estimate_PassesTheCurrentPlanState` (اسکریپت test که از `StateDays` قیمت می‌گیرد)، `Renewal_NonStaleAccount_DropsTheSentRealm` (action بدون توکن realm)، `Renewal_StaleRepickRealmNotSelectable_IsRefusedAtIssue`.
- **unit (billing)**: `IssueTopUp_DoesNotCancelAPendingPlanInvoice`، `GetInvoice_NegativeBalance_ShowsTheDebtLine`؛ `SettleWallet_Success`/`_ParallelOnSameAccount_...` حالت `Completed` را assert می‌کنند.
- **DB واقعی**: `PricingPlanRepositoryTest` کرانه‌های `GetForPurchase` را pin می‌کند.
- **فرانت**: `renewal.component.spec.ts` بازنویسی شد — preselect تک‌پلن، گزینه‌های مشتق از کرانه‌ها، محور بازِ غیرفعال با مقدار محاسبه‌شده، کارت‌های realm (فقط عنوان + غیرفعالی)، کارت پلن با بازه‌ها، payloadهای estimate/ثبت با پلن (تمدید stale با realm، خرید اول بدون accountId)، on-behalf و double-submit مثل قبل. (۲۰۲۶-۱۲-۰۶، A10:) مسیرهای خطا — رد ۴۰۰ تمدید/خرید اول دکمه را re-arm می‌کند (`submitting` false، بدون ناوبری) و estimate خط‌خورده `--` می‌گذارد بدون کشتن استریم نقل‌قول.

## باز (عمداً)

- ~~**محور bandwidth در فرم خرید**: پلنِ مقید به bandwidth از فرم قابل خرید نیست (D10)~~ — **بسته شد با Docs/36 (۲۰۲۶-۱۲-۰۵)**: محور چهارم با `AxisButtonsComponent` به فرم آمد و payload آن را می‌فرستد؛ اعتبارسنجی «سقف ترافیک در `CK_*`» هم همچنان در DB غایب است (A9 از سمت DB). CRUD ادمین (Docs/33) فرم GB دارد ولی این را نمی‌پوشاند.
- **تطبیق مبلغ رسید با واریز واقعی**: مبلغ credit همیشه = payable لحظهٔ صدور؛ اضافه‌واریزی جایی ثبت نمی‌شود (Adjust دستی).
- **انقضای فاکتور معلق**: نقل‌قول snapshot است و فاکتور معلق تا issue بعدی زنده می‌ماند — سیاست‌گذاری باز.
- **بخش ۳ ایده ۱**: تایید خودکار، هدیهٔ خالص‌صفر.
