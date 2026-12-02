import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatTableModule } from '@angular/material/table';
import {
  ButtonCloseDirective,
  ButtonDirective,
  FormControlDirective,
  CardBodyComponent,
  CardComponent,
  CardHeaderComponent,
  ModalBodyComponent,
  ModalComponent,
  ModalFooterComponent,
  ModalHeaderComponent,
  ModalTitleDirective,
} from '@coreui/angular';
import { ResultStatus } from '../../@models';
import { TranslationPipe } from '../../@services';
import { GroupsService, SaveUserGroup, UserGroupRow } from './groups.service';

@Component({
  selector: 'app-groups',
  templateUrl: './groups.component.html',
  imports: [
    FormsModule,
    MatTableModule,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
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

  readonly columns = ['code', 'title', 'threshold', 'actions'];

  rows: UserGroupRow[] = [];
  busy = false;
  visible = false;
  editing?: UserGroupRow;
  code = '';
  title = '';
  threshold = '';

  ngOnInit(): void {
    this.reload();
  }

  reload(): void {
    this.service.list().subscribe((rows) => (this.rows = rows ?? []));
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

  remove(row: UserGroupRow): void {
    if (this.busy || row.isSystem) return;

    this.busy = true;
    this.service.delete(row.id).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;
      this.reload();
    });
  }
}
