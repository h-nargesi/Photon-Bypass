import { Component, EventEmitter, Input, Output } from '@angular/core';

/** The visual style of an axis row (Docs/36): a contiguous colored strip
 * for the time/traffic axes, or evenly spread small buttons for the
 * users/bandwidth axes. */
export type AxisLayout = 'ribbon' | 'spread';

/** The ribbon color family — the axis colors of the former selects. */
export type AxisTone = 'info' | 'warning';

/**
 * One axis of the renewal form (Docs/36): the option buttons of a
 * constrained axis, or the muted strip of an open one. The host owns the
 * options and the selected value; this component only renders and reports
 * clicks — the same ownership split as `ChoiceCardsComponent`.
 */
@Component({
  selector: 'app-axis-buttons',
  templateUrl: './axis-buttons.component.html',
  styleUrl: './axis-buttons.component.scss',
})
export class AxisButtonsComponent {
  /// The option values of a constrained axis — empty for an open axis (the
  /// `disabledLabel` strip renders instead of any button).
  @Input()
  options: number[] = [];

  @Input()
  selected?: number;

  @Input()
  layout: AxisLayout = 'spread';

  @Input()
  tone: AxisTone = 'info';

  /// The small unit label printed beside every option value (روز / GB).
  @Input()
  unit?: string;

  /// An open axis renders no buttons — a muted strip with this label shows
  /// the calculator's answer instead (Docs/34 D9).
  @Input()
  disabledLabel?: string;

  @Output()
  selectedChange = new EventEmitter<number>();

  get ribbon(): boolean {
    return this.layout === 'ribbon';
  }

  pick(value: number): void {
    if (value === this.selected) return;

    this.selectedChange.emit(value);
  }
}
