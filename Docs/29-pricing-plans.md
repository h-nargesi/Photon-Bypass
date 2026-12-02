# 29 — پلن خرید و نقل‌قول فاکتور

> **English summary**: Slice 2 and the payer move of slice 3. A `PricingPlan` belongs to one user group, carries the calculator script, and constrains any of days, traffic, connections and bandwidth. Estimate, renewal and a new account share `IPlanPurchase`: the actor's group, except an admin prices and — from this slice — pays from the target user. The target must have `AllowSelfService`. The invoice stores the quote (`PlanId`, price, four limits) and `ActorId`. Settlement charges that price and does not compile the calculator again. The website plan derives days from traffic with the old formula. `Price` is only the public catalog. `SimultaneousUser` is nullable; null becomes `limitIp` 0 on x-ui and shared-users 0 on User Manager. The calculator contract is typed: the script implements `IPlanCalculator.Compute(PlanCalcInput) → PlanQuote` with `required` axes (an explicit `null` is unlimited) and a host-owned `PlanId`.

## گروه قیمت

| عامل | گروه | کیف |
|---|---|---|
| خود کاربر | گروه عامل | عامل |
| مدیر برای زیرمجموعه | گروه مدیر | مدیر |
| ادمین | گروه کاربر هدف | کاربر هدف |

مقدار روی محوری که پلن تعیین نکرده دور ریخته می‌شود و محاسبه‌گر آن محور را پر می‌کند. `null` در خروجی یعنی نامحدود.

## قرارداد محاسبه‌گر

`PricingPlan.CalculatorCode` یک کلاس C# بدون state به نام `Calculator` است که `IPlanCalculator` را پیاده می‌کند (`Domain/Plan/PlanQuote.cs`)؛ `PriceCalculator` (`Infrastructure/Services/PriceCalculator.cs`، Singleton) آن را یک‌بار per plan per process با Roslyn کامپایل می‌کند و مستقیم صدا می‌زند — بدون JSON و بدون reflection:

- `PlanQuote Compute(PlanCalcInput input)` — ورودی read-only (داده‌ی تماس یا رمز ندارد)؛ خروجی `PlanQuote`.
- `Price` و چهار محور `required` هستند: `null` یعنی نامحدود و باید **صریح** نوشته شود؛ محور جاافتاده خطای کامپایل است (CS9035)، نه مقدار پیش‌فرض.
- `PlanId` را میزبان روی `plan.Id` می‌گذارد؛ اسکریپت آن را نمی‌نویسد.
- شکست قرارداد `UserException` است: کلاس `Calculator` نیست / `IPlanCalculator` را پیاده نکرده / کامپایل نشد (diagnostics در detail). `Price < 0` هم `UserException`؛ exception خودِ فرمول بدون wrap می‌ماند (500 + Error log).
- اسکریپت در `AssemblyLoadContext.Default` لود می‌شود تا type identity با `PhotonBypass.Domain` یکی باشد.
- ویرایش اسکریپت تا restart اعمال نمی‌شود (کش per `plan_id`)؛ در این فاصله قرارداد شکسته پلن را unsellable می‌کند.
- اسکریپت پلن `website` دو mirror دارد: `WebsitePlanCalculator.Source` (moq تست) و `PricingPlan.sql` (seed) — با هم تغییر می‌کنند.

## گزارش

تمدیدها از `Renewal` خوانده می‌شوند. نامحدود در مرتب‌سازی بزرگ‌ترین مقدار است (`NULL` یک سمت).
