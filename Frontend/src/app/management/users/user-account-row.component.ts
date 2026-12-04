import { Component, Input } from '@angular/core';
import { BadgeComponent, TooltipDirective } from '@coreui/angular';
import { UserAccountRow } from '../../@models';
import { SummaryEntry, accountStatusColor, accountStatusTitle, accountSummary } from '../../@services';

/// One VPN-account line of the users list (IDEAS 5): username, realm and the
/// status badge, with the compact plan summary as a hover/focus tooltip. The
/// tooltip template lives here because CoreUI instantiates it without a view
/// context — it cannot read the parent's `@for` loop variable.
@Component({
  selector: 'app-user-account-row',
  imports: [BadgeComponent, TooltipDirective],
  templateUrl: './user-account-row.component.html',
  styleUrl: './user-account-row.component.scss',
})
export class UserAccountRowComponent {
  @Input({ required: true })
  account!: UserAccountRow;

  /// Docs/31 D2: the badge is the display state — «اتمام پلن» replaces
  /// «فعال» while the stored status is still Active
  readonly statusTitle = accountStatusTitle;
  readonly statusColor = accountStatusColor;

  get entries(): SummaryEntry[] {
    return accountSummary(this.account).filter((entry) => entry.compact);
  }
}
