/** Auto Numbering page: figures and builder tokens from the design */

export const AUTO_NUMBERING_FIGURES = {
  numberSeries: 36,
  numbersGenerated: 1254320
};

export interface BuilderToken {
  code: string;
  label: string;
}

/** Token buttons under "Format Builder" */
export const BUILDER_TOKENS: BuilderToken[] = [
  { code: '{YYYY}', label: 'Year' },
  { code: '{YY}', label: 'Year (2)' },
  { code: '{MM}', label: 'Month' },
  { code: '{DD}', label: 'Day' },
  { code: '{SITE}', label: 'Site Code' },
  { code: '{####}', label: 'Sequence' }
];

/** Extra tokens offered by "Add Token" */
export const MORE_TOKENS: BuilderToken[] = [
  { code: '{YYYYMM}', label: 'Year + Month' },
  { code: '{YYYYMMDD}', label: 'Full Date' },
  { code: '{WH}', label: 'Central Warehouse' },
  { code: '{ORG}', label: 'Org Code' },
  { code: '{DEPT}', label: 'Department' },
  { code: '{TYPE}', label: 'Type Code' }
];

export const PAGE_SIZES = [8, 10, 25];
