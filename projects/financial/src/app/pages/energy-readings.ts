import { Box, ChartColumn, ChartPie, ChartSpline, Coins, FileText, Fuel, Gauge, Leaf, List, MapPin, Percent, Zap } from 'lucide-angular';
import { FinPageConfig } from '../shared/fin.models';
import { bars, line, reportsTab } from './common';

/**
 * Energy Readings (api builds only): the single meter readings that Energy Cost adds up,
 * GET /api/financial/energy-readings (RegisterCatalog.EnergyReadings). Key figures and charts from the screen's summary.
 */
export const ENERGY_READINGS = (): FinPageConfig => ({
  slug: 'energy-readings',
  title: 'Energy Readings',
  subtitle: 'Each energy meter reading of an asset, with its consumption and cost; Energy Cost adds these up.',
  icon: Gauge,
  addLabel: 'Add Reading',
  actions: ['import', 'export'],
  kpis: [
    { label: 'Total Energy Cost', value: '-', icon: Coins, tone: 'purple' },
    { label: 'Electricity Consumption', value: '-', icon: Zap, tone: 'green' },
    { label: 'Fuel Consumption', value: '-', icon: Fuel, tone: 'purple' },
    { label: 'Avg. Unit Cost (Electricity)', value: '-', icon: Gauge, tone: 'purple' },
    { label: 'CO₂ Emission (Est.)', value: '-', icon: Leaf, tone: 'green' },
    { label: '% of Total Opex', value: '-', icon: Percent, tone: 'purple' }
  ],
  tabs: [
    { label: 'Readings Register', icon: List, view: { kind: 'main' } },
    { label: 'By Asset', icon: Box, view: { kind: 'group', by: 'assetName' } },
    { label: 'By Energy Source', icon: Zap, view: { kind: 'group', by: 'energySource' } },
    { label: 'By Location', icon: MapPin, view: { kind: 'group', by: 'location' } },
    { label: 'Energy Trend', icon: ChartSpline, view: { kind: 'widgets', ids: ['monthly', 'byCategory'] } },
    reportsTab()
  ],
  register: {
    columns: [
      { key: 'readingId', label: 'Reading', link: true, noForm: true },
      { key: 'date', label: 'Date', type: 'date', required: true },
      { key: 'assetId', label: 'Asset ID', required: true },
      { key: 'assetName', label: 'Asset Name', computed: true },
      { key: 'energySource', label: 'Energy Source', options: ['Electricity', 'Diesel', 'Natural Gas', 'Solar'] },
      { key: 'consumption', label: 'Consumption (kWh / L)', type: 'decimal', required: true },
      { key: 'unitCost', label: 'Unit Cost', type: 'rate' },
      { key: 'energyCost', label: 'Energy Cost', type: 'money', bold: true, computed: true },
      { key: 'meterId', label: 'Meter ID' },
      { key: 'category', label: 'Category', hidden: true, computed: true },
      { key: 'location', label: 'Location', hidden: true, computed: true }
    ],
    rows: [],
    idKey: 'readingId',
    dateKey: 'date',
    searchKeys: ['readingId', 'assetId', 'assetName', 'meterId'],
    searchPlaceholder: 'Search by reading, asset ID, asset name, meter...',
    filters: [{ key: 'category', label: 'Asset Category' }, { key: 'location', label: 'Location' }, { key: 'energySource', label: 'Energy Source' }],
    editable: true,
    defaults: () => ({ energySource: 'Electricity' }),
    card: { title: 'readingId', subtitle: 'assetName', figure: 'energyCost', figureLabel: 'Energy Cost' }
  },
  layout: [
    {
      cols: 'minmax(0, 1.75fr) minmax(0, 1fr)',
      cells: [
        [{ type: 'register' }],
        [
          {
            id: 'monthly', type: 'combo', title: 'Energy Cost Trend', icon: ChartColumn, labels: [], yTitle: 'Cost',
            series: [bars('Energy Cost', []), line('Consumption (kWh)', [])], rightMax: 1000
          },
          { id: 'byCategory', type: 'donut', title: 'Energy Cost by Asset Category', icon: ChartPie, center: '-', slices: [] }
        ]
      ]
    },
    {
      cols: 'minmax(0, 1fr)',
      cells: [
        [(r) => r && {
          id: 'details', type: 'kv', title: `Reading Details – ${r['readingId']}`, icon: FileText,
          fields: [
            { label: 'Date', value: r['date'] }, { label: 'Meter ID', value: r['meterId'] },
            { label: 'Asset ID', value: r['assetId'] }, { label: 'Asset Name', value: r['assetName'] },
            { label: 'Category', value: r['category'] }, { label: 'Location', value: r['location'] },
            { label: 'Energy Source', value: r['energySource'] }, { label: 'Consumption (kWh / L)', value: r['consumption'], type: 'decimal' },
            { label: 'Unit Cost', value: r['unitCost'], type: 'rate' }, { label: 'Energy Cost', value: r['energyCost'], type: 'money', highlight: true }
          ]
        }]
      ]
    }
  ]
});
