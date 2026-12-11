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
  PageEvent,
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
import { Subject, debounceTime, distinctUntilChanged } from 'rxjs';
import { EventCategory, EventType, HistoryRecord, PagedResult } from '../@models';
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
  /// server page size of the admin all-records listing (Docs/43 D5)
  readonly pageSize = 20;
  /// the admin text search fires at most one request per pause (Docs/43 D4)
  private readonly searchDebounceMs = 300;

  /// user mode columns — the issuer column replaces the old mislabeled
  /// target column (Docs/43 D3): the per-row target exists only admin-side
  private readonly userColumns: string[] = [
    'eventTimeTitle',
    'issuer',
    'category',
    'title',
    'description',
    'value',
  ];

  private readonly adminColumns: string[] = [
    'eventTimeTitle',
    'target',
    'issuer',
    'category',
    'title',
    'description',
    'value',
  ];

  displayedColumns: string[] = this.userColumns;
  dataSource!: MatTableDataSource<HistoryRecord>;
  /// the admin all-records page (server-paged); undefined in the user mode
  paged?: PagedResult<HistoryRecord>;

  @ViewChild(MatPaginator) paginator?: MatPaginator;
  @ViewChild(MatSort) sort?: MatSort;

  fromDate?: Date;
  toDate?: Date;
  loading = false;

  private search_term = '';
  private readonly search_input = new Subject<string>();

  constructor(
    private readonly service: HistoryService,
    private readonly user_service: UserService,
    private readonly translation: TranslationService
  ) {}

  private readonly destroy_ref = inject(DestroyRef);

  /// Docs/43 D2: an admin viewing no other user (the default self view)
  /// sees every user's records — any picked target, and every non-admin,
  /// keeps the per-target listing of today.
  get allMode(): boolean {
    return this.user_service.isAdmin && !this.user_service.viewingOtherUser;
  }

  get rows(): HistoryRecord[] {
    return this.paged?.items ?? [];
  }

  get page(): number {
    return this.paged?.page ?? 1;
  }

  async ngOnInit() {
    // the endpoint choice needs the identity — wait for it before the first
    // load so the admin default never fires the per-target request
    await this.user_service.user().catch(() => undefined);

    this.search_input
      .pipe(
        debounceTime(this.searchDebounceMs),
        distinctUntilChanged(),
        takeUntilDestroyed(this.destroy_ref)
      )
      .subscribe((term) => {
        this.search_term = term;
        this.loadWithFilter();
      });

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

  /// every header control (dates, search, target switch) funnels here:
  /// re-decide the mode and restart from the first page (Docs/43 D5)
  loadWithFilter() {
    const from = this.fromDate ? this.fromDate.getTime() : undefined;
    const to = this.toDate
      ? new Date(this.toDate).setHours(23, 59, 59, 999)
      : undefined;

    this.displayedColumns = this.allMode ? this.adminColumns : this.userColumns;

    if (this.allMode) {
      this.loadPage(1);
      return;
    }

    this.loading = true;
    this.service
      .load(this.user_service.targetName, from, to)
      .subscribe({
        next: (result) => {
          this.loading = false;
          this.paged = undefined;
          this.dataSource = new MatTableDataSource(result);
          if (this.paginator) this.dataSource.paginator = this.paginator;
          if (this.sort) this.dataSource.sort = this.sort;
        },
        error: () => (this.loading = false),
      });
  }

  /// admin all-records page read (Docs/43 D5): server-side paging, newest
  /// first, with the current date window and the debounced search term
  loadPage(page: number) {
    const from = this.fromDate ? this.fromDate.getTime() : undefined;
    const to = this.toDate
      ? new Date(this.toDate).setHours(23, 59, 59, 999)
      : undefined;

    this.loading = true;
    this.service
      .loadAll(page, this.search_term, from, to)
      .subscribe({
        next: (result) => {
          this.loading = false;
          this.paged = result ?? undefined;
        },
        error: () => (this.loading = false),
      });
  }

  /// server paging of the admin listing (the user mode pages client-side
  /// through MatTableDataSource)
  onPage(event: PageEvent) {
    if (!this.allMode) return;
    this.loadPage(event.pageIndex + 1);
  }

  /// keyup passes the input event; the search icon passes the input itself
  applyFilter(source: Event | HTMLInputElement) {
    const filterValue = (source instanceof HTMLInputElement
      ? source
      : (source.target as HTMLInputElement)
    ).value;

    if (this.allMode) {
      // server search: debounced, never the client page filter
      this.search_input.next(filterValue.trim());
      return;
    }

    if (!this.dataSource) return;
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

  /// the issuer cell: a null issuer is a system row (jobs, auth events)
  issuerTitle(row: HistoryRecord): string {
    return row.issuer ?? this.translation.translate('history.labels.issuer-system');
  }
}

const COLORS: string[] = ['info', 'info', 'success', 'warning', 'danger', 'danger'];
