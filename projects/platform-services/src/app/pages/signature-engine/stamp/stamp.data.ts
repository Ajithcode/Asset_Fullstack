import { sampleDMY } from 'shared-ui';
/** Stamp page: stamp library and figures from the design */

export type BorderStyle = 'solid' | 'dashed' | 'double' | 'dotted';

export interface StampDef {
  /** 0: not saved yet; the server's ids are text */
  id: number | string;
  name: string;
  category: string;
  type: 'text' | 'image';
  text: string;
  textColor: string;
  borderColor: string;
  borderStyle: BorderStyle;
  font: string;
  fontSize: number;
  includeName: boolean;
  includeDate: boolean;
  status: 'Active' | 'Inactive';
  /** Picture of an image stamp (data URL) */
  image?: string;
  /** Api mode: the design as stored, and what the signed-in user may do with it */
  stored?: ApiStamp;
  canApply?: boolean;
  canChange?: boolean;
}

export interface ApiStamp {
  id: string;
  code: string;
  name: string;
  type: string;
  text: string;
  subText: string | null;
  ringText: string | null;
  shape: string;
  color: string;
  allowedUsers: string[];
  allowedRoles: string[];
  category: string | null;
  stampKind: string | null;
  borderColor: string | null;
  borderStyle: string | null;
  font: string | null;
  fontSize: number | null;
  includeSignerName: boolean;
  includeDateTime: boolean;
  status: string;
}
export interface ApiStampRow { stamp: ApiStamp; canApply: boolean; canChange: boolean; shared: boolean; used: number }

export const stampFromApi = (r: Pick<ApiStampRow, 'stamp'> & Partial<ApiStampRow>): StampDef => {
  const s = r.stamp;
  return {
    id: s.id, name: s.name, category: s.category ?? 'Approval', type: s.stampKind === 'Image' ? 'image' : 'text', text: s.text, textColor: s.color, borderColor: s.borderColor ?? s.color,
    borderStyle: (s.borderStyle ?? 'Solid').toLowerCase() as BorderStyle, font: s.font ?? 'Segoe UI', fontSize: s.fontSize ?? 28, includeName: s.includeSignerName, includeDate: s.includeDateTime,
    status: s.status === 'Active' ? 'Active' : 'Inactive', stored: s, canApply: r.canApply, canChange: r.canChange
  };
};

/** What this page doesn't show (its own lines, ring text, who may use it) is sent back as it was, so saving never drops it */
export const stampToApi = (d: StampDef) => {
  const o = d.stored;
  const sameLines = !!o && o.includeSignerName === d.includeName && o.includeDateTime === d.includeDate;
  return {
    name: d.name.trim(), category: d.category, stampType: d.type === 'image' ? 'Image' : 'Text', text: d.text.trim(), textColor: d.textColor, borderColor: d.borderColor,
    borderStyle: d.borderStyle[0]!.toUpperCase() + d.borderStyle.slice(1), font: d.font, fontSize: d.fontSize, includeSignerName: d.includeName, includeDateTime: d.includeDate, status: d.status,
    imageData: d.type === 'image' ? d.image ?? null : null, subText: sameLines ? o.subText : null, ringText: o?.ringText ?? null, shape: o?.shape ?? null,
    type: o && o.category === d.category ? o.type : null, allowedUsers: o?.allowedUsers ?? [], allowedRoles: o?.allowedRoles ?? []
  };
};

export const STAMP_CATEGORIES = ['Approval', 'Review', 'Security', 'Document', 'Workflow', 'Finance'];
export const BORDER_STYLES: { value: BorderStyle; label: string }[] = [
  { value: 'solid', label: 'Solid' }, { value: 'dashed', label: 'Dashed' }, { value: 'double', label: 'Double' }, { value: 'dotted', label: 'Dotted' }
];
export const FONTS = ['Segoe UI', 'Arial', 'Georgia', 'Courier New', 'Times New Roman', 'Red Hat Display'];
export const FONT_SIZES = [16, 18, 20, 22, 24, 26, 28, 32, 36, 40];

/** Sample signer shown on the preview */
export const SAMPLE_SIGNER = { name: 'Neha Kulkarni', date: `${sampleDMY(-7)} 14:18` };

export const STAMP_FIGURES = {
  usedThisMonth: 486,
  documentsStamped: 1982,
  lastUsed: `Today, ${sampleDMY(-7)}`
};

const s = (id: number, name: string, category: string, color: string, status: 'Active' | 'Inactive' = 'Active', borderStyle: BorderStyle = 'solid'): StampDef => ({
  id, name, category, type: 'text', text: name, textColor: color, borderColor: color, borderStyle, font: 'Segoe UI', fontSize: 28, includeName: true, includeDate: true, status
});

export const STAMPS: StampDef[] = [
  s(1, 'APPROVED', 'Approval', '#15803D'),
  s(2, 'REVIEWED', 'Review', '#0B5ED7'),
  s(3, 'REJECTED', 'Approval', '#DC2626'),
  s(4, 'CONFIDENTIAL', 'Security', '#6D28D9'),
  s(5, 'DRAFT', 'Document', '#6B7280'),
  s(6, 'FOR INFORMATION', 'Workflow', '#2563EB'),
  s(7, 'VERIFIED', 'Review', '#15803D'),
  s(8, 'RECEIVED', 'Document', '#0B5ED7'),
  s(9, 'PAID', 'Finance', '#15803D', 'Active', 'double'),
  s(10, 'VOID', 'Finance', '#DC2626'),
  s(11, 'COPY', 'Document', '#6B7280', 'Active', 'dashed'),
  s(12, 'ORIGINAL', 'Document', '#2A1FA8'),
  s(13, 'URGENT', 'Workflow', '#DC2626'),
  s(14, 'FINAL', 'Document', '#2A1FA8'),
  s(15, 'CANCELLED', 'Approval', '#DC2626', 'Active', 'double'),
  s(16, 'ON HOLD', 'Workflow', '#B45309'),
  s(17, 'COMPLETED', 'Workflow', '#15803D'),
  s(18, 'INSPECTED', 'Review', '#0B5ED7'),
  s(19, 'CERTIFIED', 'Approval', '#6D28D9', 'Active', 'double'),
  s(20, 'ISSUED', 'Document', '#0B5ED7'),
  s(21, 'RETURNED', 'Workflow', '#B45309', 'Active', 'dashed'),
  s(22, 'CLOSED', 'Workflow', '#6B7280'),
  s(23, 'PENDING', 'Approval', '#B45309', 'Active', 'dashed'),
  s(24, 'ACCEPTED', 'Approval', '#15803D'),
  s(25, 'SUPERSEDED', 'Document', '#6B7280', 'Inactive'),
  s(26, 'ARCHIVED', 'Document', '#6B7280', 'Inactive', 'dotted'),
  s(27, 'ESCALATED', 'Workflow', '#DC2626', 'Inactive'),
  s(28, 'QUALITY CHECKED', 'Review', '#15803D', 'Inactive')
];
