import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatTableModule } from '@angular/material/table';
import {
  ButtonCloseDirective,
  ButtonDirective,
  CalloutComponent,
  CardBodyComponent,
  CardComponent,
  CardHeaderComponent,
  FormControlDirective,
  ModalBodyComponent,
  ModalComponent,
  ModalFooterComponent,
  ModalHeaderComponent,
  ModalTitleDirective,
  SpinnerComponent,
} from '@coreui/angular';
import { ResultStatus } from '../../@models';
import { TranslationPipe, printMoney } from '../../@services';
import { GroupsService, SaveUserGroup, UserGroupRow } from './groups.service';

@Component({
  selector: 'app-groups',
  templateUrl: './groups.component.html',
  styleUrl: './groups.component.scss',
  imports: [
    FormsModule,
    MatTableModule,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    CalloutComponent,
    SpinnerComponent,
    ButtonDirective,
    ButtonCloseDirective,
    FormControlDirective,
    ModalComponent,
    ModalHeaderComponent,
    ModalTitleDirective,
    ModalBodyComponent,
    ModalFooterComponent,
    TranslationPipe,
  ],
})
export class GroupsComponent implements OnInit {
  private readonly service = inject(GroupsService);

  /// the threshold is money: print it through the shared Toman formatter
  readonly printMoney = printMoney;

  readonly columns = ['code', 'title', 'threshold', 'actions'];

  rows: UserGroupRow[] = [];
  /// list load, separate from the save/delete `busy` flag
  loading = false;
  busy = false;
  visible = false;
  editing?: UserGroupRow;
  code = '';
  title = '';
  threshold = '';

  /// the group the delete confirmation is about; the delete is sent on the
  /// modal's button only — the row button just asks
  deleting?: UserGroupRow;
  confirm_visible = false;

  ngOnInit(): void {
    this.reload();
  }

  reload(): void {
    this.loading = true;
    this.service.list().subscribe({
      next: (rows) => {
        this.rows = rows ?? [];
        this.loading = false;
      },
      error: () => (this.loading = false),
    });
  }

  openCreate(): void {
    this.editing = undefined;
    this.code = '';
    this.title = '';
    this.threshold = '';
    this.visible = true;
  }

  openEdit(row: UserGroupRow): void {
    this.editing = row;
    this.code = row.code;
    this.title = row.title;
    this.threshold = row.threshold == null ? '' : String(row.threshold);
    this.visible = true;
  }

  save(): void {
    if (this.busy || !this.title.trim()) return;

    const model: SaveUserGroup = {
      title: this.title.trim(),
      threshold: this.threshold.trim() === '' ? null : Number(this.threshold),
    };
    if (this.editing) model.id = this.editing.id;
    else model.code = this.code.trim();

    this.busy = true;
    this.service.save(model).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;
      this.visible = false;
      this.reload();
    });
  }

  askRemove(row: UserGroupRow): void {
    if (this.busy || row.isSystem) return;

    this.deleting = row;
    this.confirm_visible = true;
  }

  remove(): void {
    const row = this.deleting;
    if (this.busy || !row) return;

    this.busy = true;
    this.service.delete(row.id).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;
      this.confirm_visible = false;
      this.deleting = undefined;
      this.reload();
    });
  }
}
