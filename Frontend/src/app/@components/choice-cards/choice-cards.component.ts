import { Component, EventEmitter, Input, Output } from '@angular/core';

/** One selectable card: identity, caption lines and the disabled flag. */
export interface ChoiceCard {
  id: number;
  title: string;
  subtitle?: string[];
  disabled?: boolean;
}

/**
 * The card picker of the purchase flow (Docs/34 D7): realms and pricing
 * plans render as clickable cards — a combobox hides the caption and the
 * range hints the choice deserves. The host owns the list and the selected
 * id; this component only renders and reports clicks.
 */
@Component({
  selector: 'app-choice-cards',
  templateUrl: './choice-cards.component.html',
  styleUrl: './choice-cards.component.scss',
})
export class ChoiceCardsComponent {
  @Input({ required: true })
  items: ChoiceCard[] = [];

  @Input()
  selectedId?: number;

  @Output()
  selected = new EventEmitter<number>();

  select(item: ChoiceCard): void {
    if (item.disabled || item.id === this.selectedId) return;

    this.selected.emit(item.id);
  }
}
