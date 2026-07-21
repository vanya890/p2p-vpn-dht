export const ARIA_UTILS = {
  button: {
    loading: (label?: string) => ({
      'aria-busy': 'true',
      'aria-label': label || 'Loading',
    }),
    expanded: (isExpanded: boolean, label?: string) => ({
      'aria-expanded': String(isExpanded),
      'aria-haspopup': 'true',
      'aria-label': label,
    }),
    withLabel: (label: string) => ({
      'aria-label': label,
    }),
  },
  modal: {
    standard: (title: string, describedBy?: string) => ({
      'role': 'dialog',
      'aria-modal': 'true',
      'aria-labelledby': describedBy || undefined,
      'aria-label': title,
    }),
  },
  progress: {
    standard: (value: number, min: number, max: number, label: string) => ({
      role: 'progressbar',
      'aria-valuenow': value,
      'aria-valuemin': min,
      'aria-valuemax': max,
      'aria-label': label,
    }),
  },
  status: {
    loading: (label: string) => ({
      role: 'status',
      'aria-label': label,
    }),
    alert: (label: string) => ({
      role: 'alert',
      'aria-live': 'polite',
      'aria-atomic': 'true',
      'aria-label': label,
    }),
  },
  switch: {
    standard: (checked: boolean, label: string) => ({
      role: 'switch',
      'aria-checked': String(checked),
      'aria-label': label,
    }),
  },
  menu: {
    standard: (label: string, describedBy?: string) => ({
      role: 'menu',
      'aria-labelledby': describedBy || undefined,
      'aria-label': label,
    }),
  },
  list: {
    standard: (label: string) => ({
      role: 'list',
      'aria-label': label,
    }),
  },
  table: {
    standard: (label: string) => ({
      role: 'table',
      'aria-label': label,
    }),
  },
  tooltip: {
    standard: (shown: boolean, label: string) => ({
      role: 'tooltip',
      'aria-hidden': String(!shown),
      'aria-label': label,
    }),
  },
  input: {
    withError: (hasError: boolean, errorId?: string) => ({
      'aria-invalid': String(hasError),
      'aria-describedby': errorId,
    }),
  },
  windowControls: {
    minimize: { 'aria-label': 'Minimize' },
    maximize: { 'aria-label': 'Maximize' },
    close: { 'aria-label': 'Close' },
  },
};

export type AriaUtils = typeof ARIA_UTILS;
