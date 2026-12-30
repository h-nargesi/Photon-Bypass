# 28 — گروه‌های کاربری و آستانهٔ صاحب کیف

> **English summary**: Slice 1 of idea 1. A `UserGroup` has a stable `Code`, a title, and a threshold (`int?`, null or ≤ 0). Membership is `PanelUser.GroupId`. Website registration joins `website`. A manager-created user joins that manager's current group. An admin-created user with an owner joins the owner's group; with no owner the user joins `website` unless the admin sends another group. Later owner or manager-group changes do not move existing users. Only an admin `set-group` does. The admin's own `GroupId` stays null. The hourly wallet sweep and the purchase floor read the wallet owner's group: a null threshold turns the sweep off for that group's members and treats the purchase floor as 0. `UserTypes.OldUser` is no longer read. A normal purchase finishes only when the balance covers the price. The threshold is a separate floor.

The effective floor now reads the personal override first, then the mandatory group threshold. The financial blocking evaluator uses that rule in its batched sweep. See [Docs/57](57-finance-phase2-receipts-and-blocking.md).

## تصمیم‌ها

| # | تصمیم |
|---|---|
| D1 | گروه: `Code` ثابت، عنوان، `Threshold` خالی یا ≤ ۰. عضو بودن یعنی `PanelUser.GroupId`. گروه `website` حذف نمی‌شود. |
| D2 | ثبت‌نام وب‌سایت → `website`. مدیر، کاربر را در گروه فعلی خودش می‌سازد. ادمین با `Owner`، گروه همان مدیر را می‌گذارد. بدون مالک، گروه `website` است مگر ادمین گروه دیگری بفرستد. مدیر بدون گروه کاربر نمی‌سازد. |
| D3 | عوض شدن گروه مدیر و `SetOwner` عضویت را جابه‌جا نمی‌کنند. فقط ادمین با فرم گروه عضویت را عوض می‌کند. |
| D4 | آستانه مال صاحب کیف است. `null` تور ساعتی آن اعضا را خاموش می‌کند و کف خرید را ۰ می‌گیرد. `ManagementOptions.WalletDeactivationThreshold` حذف شد (کلید باقی‌مانده در config یک‌release هشدار startup می‌گیرد — `RequiredSettingsGuard.RetiredKeyWarnings`). آستانه با `IGroupThreshold` از روی `user_id` خوانده می‌شود، **بدون فیلتر status**: کاربر غیرفعال‌شده هم کف گروه خودش را در آبشار بدهی نگه می‌دارد (پیش‌تر `GetActiveUser` کف را برای او صفر می‌کرد و خریدهایش بیش از اندازه رد می‌شد). ارزیابی رویدادی (`Evaluate`) فقط برای کاربر پنلِ فعال اجرا می‌شود — اعتبار نباید کانفیگِ کاربرِ غیرفعال‌شده توسط ادمین را روشن کند؛ `set-status` هنگام فعال‌سازی مجدد آن را برمی‌گرداند. |
| D5 | حذف خواندن `OldUser` یعنی پرداخت کامل. آستانه جای اعتبار قدیمی را نمی‌گیرد. بیت `OldUser` رزرو می‌ماند و خوانده نمی‌شود. |
| D6 | اگر دیتابیس زنده ردیف داشته باشد، شروع فرایند هر کاربر غیر ادمینِ بدون گروه را به `website` می‌برد. از روی `Owner` حدس زده نمی‌شود. |

`AllowSelfService` می‌ماند (تا Docs/40 — ۲۰۲۶-۱۲-۰۷ حذف و در نردبان `Type` ادغام شد). `CalculationMethod` (ستون و FK) در Docs/29 حذف شد؛ بیت `AllowMonthly` مثل `OldUser` رزرو است و خوانده نمی‌شود.

## سطح

- `Database/LocalDatabase/UserGroup.sql` قبل از `PanelUser.sql`. `PanelUser.GroupId` در نصب تازه و با `ALTER` روی جدول موجود.
- `IUserGroupAssignment.AssignOnCreate`، `IGroupThreshold`، `UserGroupBackfill`.
- API ادمین: `GET /api/user-group/list`، `POST /api/user-group/save`، `POST /api/user-group/delete`، `POST /api/user/set-group`.
- فرانت: `/groups` و انتخاب گروه در ساخت کاربر و منوی کاربران، فقط برای ادمین.
