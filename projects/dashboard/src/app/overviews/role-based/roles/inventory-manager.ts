import {
  Bell, Box, Boxes, ChartColumn, CircleAlert, ClipboardList, HardHat, Info, RefreshCw, ShoppingCart, TriangleAlert, Truck,
} from 'lucide-angular';
import { RoleBoard } from '../../../ov/board/board.model';
import { ALL_SITES, bannerFilters, inr } from './shared';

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
    { label: 'Total Items', value: '0', icon: Boxes, tone: 'blue' },
    { label: 'Total Stock Value', value: inr(0), icon: Boxes, tone: 'blue' },
    { label: 'Low Stock Items', value: '0', icon: ClipboardList, tone: 'blue' },
    { label: 'Out of Stock Items', value: '0', icon: TriangleAlert, tone: 'red' },
    { label: 'Pending Purchase Orders', value: '0', icon: ShoppingCart, tone: 'blue', extra: inr(0) },
    { label: 'Inventory Turnover', value: '0x', icon: Box, tone: 'purple' },
  ],
  panels: [
    {
      title: 'Stock Status Overview', icon: Box, span: 4,
      widgets: [{
        kind: 'donut', center: '0', centerLabel: 'Total Items',
        slices: [
          { name: 'In Stock', value: 0, tone: 'green', pct: '' },
          { name: 'Low Stock', value: 0, tone: 'amber', pct: '' },
          { name: 'Out of Stock', value: 0, tone: 'red', pct: '' },
          { name: 'In Transit', value: 0, tone: 'grey', pct: '' },
          { name: 'Reserved', value: 0, tone: 'blue', pct: '' },
        ],
      }],
    },
    {
      title: 'Inventory Movement (Last 30 Days)', icon: ChartColumn, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: ['Receipts', 'Issues', 'Transfers', 'Adjustments'], min: 0, max: 10, format: 'k',
        showValues: true, legend: false, height: 190, barTones: ['green', 'purple', 'sky', 'blue'],
        series: [{ name: 'Movements', values: [0, 0, 0, 0] }],
      }],
    },
    {
      title: 'Stock Value by Category', icon: ChartColumn, span: 4,
      widgets: [{ kind: 'hbars', ramp: true, rows: [] }],
    },
    {
      title: 'Low Stock & Replenishment', icon: ClipboardList, span: 4,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Item Code' }, { label: 'Item Description' }, { label: 'Stock', align: 'center' }, { label: 'Min. Level', align: 'center' }, { label: 'Status', align: 'center' }],
        rows: [],
        button: { label: 'Generate Replenishment', icon: ShoppingCart },
      }],
    },
    {
      title: 'Purchase Order Status', icon: HardHat, span: 4,
      widgets: [{
        kind: 'donut', center: '0', centerLabel: 'POs',
        slices: [
          { name: 'Completed', value: 0, tone: 'green', pct: '' },
          { name: 'In Progress', value: 0, tone: 'blue', pct: '' },
          { name: 'Partially Received', value: 0, tone: 'amber', pct: '' },
          { name: 'Overdue', value: 0, tone: 'red', pct: '' },
          { name: 'Cancelled', value: 0, tone: 'grey', pct: '' },
        ],
      }],
    },
    {
      title: 'Key Alerts & Action Items', icon: Bell, span: 4, viewAll: true,
      widgets: [{ kind: 'alerts', items: [
        { icon: TriangleAlert, tone: 'red', strong: '0', text: 'items are out of stock – immediate action required' },
        { icon: CircleAlert, tone: 'amber', strong: '0', text: 'items are below minimum stock level' },
        { icon: Info, tone: 'blue', strong: '0', text: 'purchase orders are overdue' },
        { icon: Truck, tone: 'blue', strong: '0', text: 'purchase orders expected in next 7 days' },
        { icon: RefreshCw, tone: 'blue', strong: '0', text: 'items are reserved for work orders' },
      ] }],
    },
  ],
};
