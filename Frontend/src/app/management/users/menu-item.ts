import { UserRow } from '../../@models';

/// One entry of the users ⋮ menu and of the user card's action block (IDEAS
/// 5 D7): one shared list — the card renders exactly what the menu offers.
export interface MenuItem {
  key: string;

  /// Icon of the subset as `[cIcon]` takes it (an SVG markup or its paths).
  icon: string | string[];

  /// Translation path under `management.users.actions.`
  label: string;

  /// Executes against the row the menu was built for.
  run(row: UserRow): void;
}
