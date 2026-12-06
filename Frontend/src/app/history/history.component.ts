import { CommonModule } from '@angular/common';
import {
  AfterViewInit,
  Component,
  DestroyRef,
  ViewChild,
  inject,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { provideNativeDateAdapter } from '@angular/material/core';
import {
  MatPaginator,
  MatPaginatorIntl,
  MatPaginatorModule,
} from '@angular/material/paginator';
import { MatSort, MatSortModule } from '@angular/material/sort';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import {
  CardBodyComponent,
  CardComponent,
  CardHeaderComponent,
  ColComponent,
  FormControlDirective,
  InputGroupComponent,
  InputGroupTextDirective,
  RowComponent,
  SpinnerComponent,
} from '@coreui/angular';
import { EventCategory, EventType, HistoryRecord } from '../@models';
import { TranslationPipe, TranslationService, UserService, printMoney } from '../@services';
import { HistoryService } from './history.service';

import { MatDatepickerModule } from '@angular/material/datepicker';
import { IconDirective } from '@coreui/icons-angular';
import { ICON_SUBSET } from '../@icons';
import { PaginatorInt } from './paginator-int';

@Component({
  selector: 'app-history',
  imports: [
    CommonModule,
    FormsModule,
    RowComponent,
    ColComponent,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    InputGroupComponent,
    InputGroupTextDirective,
    IconDirective,
    FormControlDirective,
    SpinnerComponent,
    TranslationPipe,
    MatTableModule,
    MatSortModule,
    MatPaginatorModule,
    MatDatepickerModule,
  ],
  templateUrl: './history.component.html',
  styleUrl: './history.component.scss',
  providers: [
    HistoryService,
    provideNativeDateAdapter(),
    {
      provide: MatPaginatorIntl,
      useClass: PaginatorInt,
    },
  ],
})
export class HistoryComponent implements AfterViewInit {
  readonly icons = ICON_SUBSET;
  /// the transaction price is money: the shared Toman formatter, never raw
  readonly printMoney = printMoney;
  readonly displayedColumns: string[] = [
    'eventTimeTitle',
    'target',
    'category',
    'title',
    'value',
  ];
  dataSource!: MatTableDataSource<HistoryRecord>;
  
  @ViewChild(MatPaginator) paginator?: MatPaginator;
  @ViewChild(MatSort) sort?: MatSort;

  fromDate?: Date;
  toDate?: Date;
  loading = false;

  constructor(
    private readonly service: HistoryService,
    private readonly user_service: UserService,
    private readonly translation: TranslationService
  ) {}

  private readonly destroy_ref = inject(DestroyRef);

  ngOnInit() {
    this.loadWithFilter();
    this.user_service.onTargetChanged
      .pipe(takeUntilDestroyed(this.destroy_ref))
      .subscribe(() => {
        this.loadWithFilter();
      });
  }

  ngAfterViewInit() {
    if (this.dataSource) {
      if (this.paginator) this.dataSource.paginator = this.paginator;
      if (this.sort) this.dataSource.sort = this.sort;
    }
  }

  loadWithFilter() {
    const from = this.fromDate ? this.fromDate.getTime() : undefined;
    const to = this.toDate
      ? new Date(this.toDate).setHours(23, 59, 59, 999)
      : undefined;

    this.loading = true;
    this.service
      .load(this.user_service.targetName, from, to)
      .subscribe({
        next: (result) => {
          this.loading = false;
          this.dataSource = new MatTableDataSource(result);
          if (this.paginator) this.dataSource.paginator = this.paginator;
          if (this.sort) this.dataSource.sort = this.sort;
        },
        error: () => (this.loading = false),
      });
  }

  /// keyup passes the input event; the search icon passes the input itself
  applyFilter(source: Event | HTMLInputElement) {
    if (!this.dataSource) return;
    const filterValue = (source instanceof HTMLInputElement
      ? source
      : (source.target as HTMLInputElement)
    ).value;
    this.dataSource.filter = filterValue.trim().toLowerCase();

    if (this.dataSource.paginator) {
      this.dataSource.paginator.firstPage();
    }
  }

  getColor(type: EventType): string {
    return COLORS[type];
  }

  /// the category cell prints the enum's label, never its number: the API
  /// serializes `EventCategory` as a raw number, so the key is built from
  /// the enum's member name like the wallet page does for its statuses
  categoryTitle(row: HistoryRecord): string {
    return this.translation.translate(
      'history.category.' + EventCategory[row.category]
    );
  }
}

const COLORS: string[] = ['info', 'info', 'success', 'warning', 'danger', 'danger'];
