# 29 — پلن خرید و نقل‌قول فاکتور

> **English summary**: Slice 2 and the payer move of slice 3. A `PricingPlan` belongs to one user group, carries the calculator script, and constrains any of days, traffic, connections and bandwidth. Estimate, renewal and a new account share `IPlanPurchase`: the actor's group, except an admin prices and — from this slice — pays from the target user. The target must have `AllowSelfService`. The invoice stores the quote (`PlanId`, price, four limits) and `ActorId`. Settlement charges that price and does not compile the calculator again. The website plan derives days from traffic with the old formula. `Price` is only the public catalog. `SimultaneousUser` is nullable; null becomes `limitIp` 0 on x-ui and shared-users 0 on User Manager.

## گروه قیمت

| عامل | گروه | کیف |
|---|---|---|
| خود کاربر | گروه عامل | عامل |
| مدیر برای زیرمجموعه | گروه مدیر | مدیر |
| ادمین | گروه کاربر هدف | کاربر هدف |

مقدار روی محوری که پلن تعیین نکرده دور ریخته می‌شود و محاسبه‌گر آن محور را پر می‌کند. `null` در خروجی یعنی نامحدود.

## گزارش

تمدیدها از `Renewal` خوانده می‌شوند. نامحدود در مرتب‌سازی بزرگ‌ترین مقدار است (`NULL` یک سمت).
