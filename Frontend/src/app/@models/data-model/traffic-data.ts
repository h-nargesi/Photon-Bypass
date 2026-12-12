export interface TrafficDataModel {
  title: string;
  collections: TrafficData[];
  labels: string[];

  /// The full day title of each label column without the year (e.g. «07 آذر») —
  /// the chart tooltip; absent in older payloads, the tooltip falls back to the axis label.
  tooltipLabels?: string[];
}

export interface TrafficData {
  title: string;
  data: number[];
}
