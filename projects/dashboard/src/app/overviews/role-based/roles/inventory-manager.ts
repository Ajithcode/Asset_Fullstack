import {
  Bell, Box, Boxes, ChartColumn, CircleAlert, ClipboardList, HardHat, Info, RefreshCw, ShoppingCart, TriangleAlert, Truck,
} from 'lucide-angular';
import { RoleBoard } from '../../../ov/board/board.model';
import { ALL_SITES, bannerFilters } from './shared';

const LOW = { text: 'Low Stock', status: 'amber' } as const;

export const INVENTORY_MANAGER: RoleBoard = {
  key: 'inventory-manager',
  label: 'Inventory Manager',
  icon: Box,
  heading: 'Inventory Manager',
  subtitle: 'Real-time inventory, stock levels, movements, consumption and replenishment insights.',
  boardTitle: 'Inventory Manager Dashboard',
  boardSubtitle: 'Stock levels, movements, consumption, valuation and replenishment status.',
  filters: bannerFilters('user', ALL_SITES),
  kpis: [
    { label: 'Total Items', value: '12,840', icon: Boxes, tone: 'blue', delta: '+3.2%' },
    { label: 'Total Stock Value', value: 'INR 6.48M', icon: Boxes, tone: 'blue', delta: '+2.9%' },
    { label: 'Low Stock Items', value: '320', icon: ClipboardList, tone: 'blue', delta: '+18.5%', good: false },
    { label: 'Out of Stock Items', value: '48', icon: TriangleAlert, tone: 'red', delta: '+9.1%', good: false },
    { label: 'Pending Purchase Orders', value: '62', icon: ShoppingCart, tone: 'blue', extra: 'INR 1.24M' },
    { label: 'Inventory Turnover', value: '4.2x', icon: Box, tone: 'purple', delta: '+0.6x' },
  ],
  panels: [
    {
      title: 'Stock Status Overview', icon: Box, span: 4,
      widgets: [{
        kind: 'donut', center: '12,840', centerLabel: 'Total Items',
        slices: [
          { name: 'In Stock', value: 10920, tone: 'green', pct: '(85.1%)' },
          { name: 'Low Stock', value: 320, tone: 'amber', pct: '(2.5%)' },
          { name: 'Out of Stock', value: 48, tone: 'red', pct: '(0.4%)' },
          { name: 'In Transit', value: 420, tone: 'grey', pct: '(3.3%)' },
          { name: 'Reserved', value: 1132, tone: 'blue', pct: '(8.8%)' },
        ],
      }],
    },
    {
      title: 'Inventory Movement (Last 30 Days)', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: ['Receipts', 'Issues', 'Transfers', 'Adjustments'], min: 0, max: 10000, format: 'k',
        showValues: true, legend: false, height: 190, barTones: ['green', 'purple', 'sky', 'blue'],
        series: [{ name: 'Movements', values: [8420, 7560, 1320, 680] }],
      }],
    },
    {
      title: 'Stock Value by Category', icon: ChartColumn, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: [
        { label: 'Spare Parts', value: 'INR 2.14M (33.0%)', pct: 100 },
        { label: 'Consumables', value: 'INR 1.32M (20.4%)', pct: 67 },
        { label: 'Tools & Instruments', value: 'INR 0.96M (14.8%)', pct: 50 },
        { label: 'Maintenance Supplies', value: 'INR 0.72M (11.1%)', pct: 38 },
        { label: 'IT & Network', value: 'INR 0.68M (10.5%)', pct: 35 },
        { label: 'Other Items', value: 'INR 0.66M (10.2%)', pct: 33 },
      ] }],
    },
    {
      title: 'Low Stock & Replenishment', icon: ClipboardList, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Item Code' }, { label: 'Item Description' }, { label: 'Stock', align: 'center' }, { label: 'Min. Level', align: 'center' }, { label: 'Status', align: 'center' }],
        rows: [
          ['SP-10021', 'Bearing 6205', '12', '50', LOW],
          ['SP-10144', 'Drive Belt (A-42)', '18', '60', LOW],
          ['EL-20031', 'MCB 32A', '8', '25', LOW],
          ['TL-30007', 'Cutting Tool Insert', '20', '80', LOW],
          ['CN-40012', 'Cleaning Solvent (5L)', '6', '30', LOW],
        ],
        button: { label: 'Generate Replenishment', icon: ShoppingCart },
      }],
    },
    {
      title: 'Purchase Order Status', icon: HardHat, span: 4,
      widgets: [{
        kind: 'donut', center: '62', centerLabel: 'POs',
        slices: [
          { name: 'Completed', value: 38, tone: 'green', pct: '(61.3%)' },
          { name: 'In Progress', value: 12, tone: 'blue', pct: '(19.4%)' },
          { name: 'Partially Received', value: 6, tone: 'amber', pct: '(9.7%)' },
          { name: 'Overdue', value: 4, tone: 'red', pct: '(6.5%)' },
          { name: 'Cancelled', value: 2, tone: 'grey', pct: '(3.2%)' },
        ],
      }],
    },
    {
      title: 'Key Alerts & Action Items', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: '48', text: 'items are out of stock – immediate action required' },
        { icon: CircleAlert, tone: 'amber', strong: '320', text: 'items are below minimum stock level' },
        { icon: Info, tone: 'blue', strong: '4', text: 'purchase orders are overdue (INR 0.32M)' },
        { icon: Truck, tone: 'blue', strong: '6', text: 'purchase orders expected in next 7 days' },
        { icon: RefreshCw, tone: 'blue', strong: '1,132', text: 'items are reserved for work orders' },
      ] }],
    },
  ],
};
