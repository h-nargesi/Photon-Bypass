import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatTableModule } from '@angular/material/table';
import {
  CardBodyComponent,
  CardComponent,
  CardHeaderComponent,
  FormControlDirective,
  FormSelectDirective,
  InputGroupComponent,
  InputGroupTextDirective,
} from '@coreui/angular';
import { IconDirective } from '@coreui/icons-angular';
import { printMoney, printTraffic, TranslationPipe } from '../../@services';
import { ICON_SUBSET } from '../../@icons';
import { RenewalReportRow, RenewalsService } from './renewals.service';

@Component({
  selector: 'app-renewals',
  templateUrl: './renewals.component.html',
  imports: [
    FormsModule,
    MatTableModule,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    FormControlDirective,
    FormSelectDirective,
    InputGroupComponent,
    InputGroupTextDirective,
    IconDirective,
    TranslationPipe,
  ],
})
export class RenewalsComponent implements OnInit {
  private readonly service = inject(RenewalsService);

  readonly columns = ['username', 'connections', 'days', 'traffic', 'bandwidth', 'price', 'created'];

  /// the keys the server sorts by; anything else falls back to newest first
  readonly sorts = ['created', 'connections', 'days', 'traffic', 'bandwidth', 'price'];

  // Docs/24 D8: a report prints bytes through the shared formatter, never raw
  readonly printTraffic = printTraffic;
  readonly printMoney = printMoney;
  readonly icons = ICON_SUBSET;

  rows: RenewalReportRow[] = [];
  username = '';
  sort = 'created';

  ngOnInit(): void {
    this.reload();
  }

  reload(): void {
    this.service.list(this.username, this.sort).subscribe((rows) => (this.rows = rows ?? []));
  }
}
