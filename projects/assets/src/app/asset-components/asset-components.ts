import { Component, HostListener } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import {
  LucideAngularModule,
  Battery,
  Box,
  Cable,
  ChevronDown,
  ArrowLeft,
  ChevronLeft,
  ChevronRight,
  CircleGauge,
  CirclePlus,
  CircuitBoard,
  Cog,
  Component as ComponentIcon,
  Cpu,
  Cylinder,
  Droplets,
  EllipsisVertical,
  Eye,
  Fan,
  FileText,
  FolderTree,
  Fuel,
  Gauge,
  History,
  Inbox,
  Paperclip,
  Plus,
  Puzzle,
  Replace,
  Search,
  Settings,
  Snowflake,
  SquarePen,
  Thermometer,
  Trash2,
  Waves,
  Wind,
  Wrench,
  X,
  Zap,
} from 'lucide-angular';
import { SAMPLE_ASSETS, mockOnly } from 'shared-ui';
import { ComponentMaintenance, type MaintenanceData } from './component-maintenance/component-maintenance';
import { ComponentServiceHistory, buildMockServiceHistory, type ServiceRecord } from './component-service-history/component-service-history';
import {
  ComponentReplacement, DATA_SOURCES, ENTITY_TYPES, EntityKind, REPLACEMENT_REASONS, SPARE_PARTS, SparePart, WORK_ORDERS, WorkOrderRef,
} from './component-replace.data';
import { ComponentDocuments, type ComponentDocument } from './component-documents/component-documents';
import { ComponentAttachments, type ComponentAttachment } from './component-attachments/component-attachments';
import { ComponentOverview } from './component-overview/component-overview';

type ComponentStatus = 'Active' | 'Under Maintenance' | 'Needs Replacement' | 'Inactive';
type LifeUnit = 'hrs' | 'months';
type AssetTab = 'overview' | 'components' | 'maintenance' | 'service' | 'documents' | 'attachments';

interface TabMeta {
  title: string;
  subtitle: string;
  scope: 'asset' | 'component';
}

export interface AssetComponent {
  id: number;
  name: string;
  tag: string;
  model: string;
  manufacturer: string;
  partNumber: string;
  serialNumber: string;
  /** ISO dates (yyyy-mm-dd); empty when unknown. */
  installedDate: string;
  expectedReplacement: string;
  /** Life used so far and the rated life, for the life-cycle bar. 0 total = not tracked. */
  lifeUsed: number;
  lifeTotal: number;
  lifeUnit: LifeUnit;
  status: ComponentStatus;
  description: string;
  icon: keyof AssetComponents['componentIcons'];
  children: AssetComponent[];
  /** Structure node (a grouping added with "Add Structure"), not a physical part. */
  structure?: boolean;
  /** Entity classification (review 4.6); default Installed Component. */
  entity?: EntityKind;
  /** ISO date the previous unit was removed (last replacement); empty when never removed. */
  removalDate?: string;
  /** Component warranty expiry (from Warranty & Contracts); defaults to installed date + 2 years. */
  warrantyExpiry?: string;
  /** Replacement / installation history, newest first. */
  replacements?: ComponentReplacement[];
  /** Maintenance plan and history, created on first visit to the Maintenance tab. */
  maintenance?: MaintenanceData;
  /** Service log, created on first visit to the Service History tab. */
  serviceHistory?: ServiceRecord[];
  /** Documents, created on first visit to the Documents tab. */
  documents?: ComponentDocument[];
  /** Attachments, created on first visit to the Attachments tab. */
  attachments?: ComponentAttachment[];
}

interface AssetRecord {
  name: string;
  tag: string;
  type: string;
  model: string;
  manufacturer: string;
  location: string;
  area: string;
  custodian: string;
  status: 'Active' | 'Under Maintenance' | 'In Repair';
  icon: keyof AssetComponents['componentIcons'];
  components: AssetComponent[];
}

type ComponentForm = Omit<AssetComponent, 'id' | 'children' | 'icon'> & { parentId: number | null };

let nextId = 1;

function part(
  name: string,
  tag: string,
  icon: AssetComponent['icon'],
  details: Partial<Omit<AssetComponent, 'id' | 'name' | 'tag' | 'icon'>> = {},
): AssetComponent {
  return {
    id: nextId++,
    name,
    tag,
    icon,
    model: details.model ?? '',
    manufacturer: details.manufacturer ?? '',
    partNumber: details.partNumber ?? '',
    serialNumber: details.serialNumber ?? '',
    installedDate: details.installedDate ?? '',
    expectedReplacement: details.expectedReplacement ?? '',
    lifeUsed: details.lifeUsed ?? 0,
    lifeTotal: details.lifeTotal ?? 0,
    lifeUnit: details.lifeUnit ?? 'hrs',
    status: details.status ?? 'Active',
    description: details.description ?? '',
    children: details.children ?? [],
    ...(details.entity ? { entity: details.entity } : {}),
    ...(details.removalDate ? { removalDate: details.removalDate } : {}),
    ...(details.warrantyExpiry ? { warrantyExpiry: details.warrantyExpiry } : {}),
    ...(details.replacements ? { replacements: details.replacements } : {}),
  };
}

const REL_ANCHOR = Date.UTC(2026, 9, 15);
/** Shifts a template date so the demo data is relative to today (the template was written on REL_ANCHOR). */
function rel(iso: string): string {
  const t = new Date();
  const shift = Math.round((Date.UTC(t.getFullYear(), t.getMonth(), t.getDate()) - REL_ANCHOR) / 86_400_000);
  return new Date(Date.parse(iso) + shift * 86_400_000).toISOString().slice(0, 10);
}

function buildRawAssets(): AssetRecord[] {
  return [
    {
      name: 'Generator 250 kVA',
      tag: 'AST-0001',
      type: 'Generator',
      model: 'G250',
      manufacturer: 'Meridian Power',
      location: 'Riverside Plant - Production Block 1',
      area: 'Plant Room',
      custodian: 'Rohan Desai',
      status: 'Active',
      icon: 'generator',
      components: [
        part('Engine Assembly', 'ENG-001', 'engine', {
          model: 'MP-250D-E', manufacturer: 'Meridian Power', partNumber: '490-1022', serialNumber: 'SN-ENG-2026-001',
          installedDate: rel('2026-01-15'), lifeUsed: 4000, lifeTotal: 30000, entity: 'Sub-asset',
          description: 'Diesel engine assembly including the intake and lubrication filters. Independently managed sub-asset.',
          children: [
            part('Air Filter', 'AF-001', 'filter', {
              model: 'MP-AF250', manufacturer: 'Meridian Power', partNumber: '1R-1808', serialNumber: 'SN-AF-2026-001',
              installedDate: rel('2026-01-15'), expectedReplacement: rel('2027-01-15'), lifeUsed: 4000, lifeTotal: 10000,
              description: 'Primary air filter for engine air intake system.',
            }),
            part('Fuel Filter', 'FF-001', 'fuel', {
              model: 'MP-FF250', manufacturer: 'Meridian Power', partNumber: '1R-0751', serialNumber: 'SN-FF-2026-001',
              installedDate: rel('2026-01-15'), expectedReplacement: rel('2026-11-15'), lifeUsed: 4000, lifeTotal: 5000,
              description: 'Secondary fuel filter protecting the injection system.',
            }),
            part('Oil Filter', 'OF-001', 'oil', {
              model: 'MP-OF250', manufacturer: 'Meridian Power', partNumber: '1R-0739', serialNumber: 'SN-OF-2026-001',
              installedDate: rel('2026-01-15'), expectedReplacement: rel('2026-09-30'), lifeUsed: 4000, lifeTotal: 4000,
              status: 'Under Maintenance', description: 'Full-flow engine oil filter.',
              removalDate: '2026-01-15', warrantyExpiry: '2027-01-15',
              replacements: [
                {
                  date: '2026-01-15', action: 'Replaced', removedSerial: 'SN-OF-2025-014', newSerial: 'SN-OF-2026-001',
                  reason: 'Preventive replacement', sparePart: 'SP-OF-1R0739 Engine Oil Filter', workOrder: 'WO-2026-0102',
                  partCost: 38, labourCost: 45, warrantyExpiry: '2027-01-15', by: 'Kabir Shah',
                },
                {
                  date: '2025-07-02', action: 'Installed', removedSerial: '–', newSerial: 'SN-OF-2025-014',
                  reason: 'Commissioning', sparePart: '–', workOrder: 'WO-2025-0688', partCost: 0, labourCost: 0,
                  warrantyExpiry: '2026-07-02', by: 'Meridian Power Service',
                },
              ],
            }),
            part('Turbo Charger', 'TC-001', 'turbo', {
              model: 'MP-TC250', manufacturer: 'Meridian Power', partNumber: '358-1471', serialNumber: 'SN-TC-2026-001',
              installedDate: rel('2026-01-15'), expectedReplacement: rel('2030-01-15'), lifeUsed: 4000, lifeTotal: 25000,
              description: 'Exhaust-driven turbocharger for the engine air supply.',
            }),
          ],
        }),
        part('Alternator', 'ALT-001', 'alternator', {
          model: 'LC6114', manufacturer: 'Leroy-Somer', partNumber: 'LS-6114-250', serialNumber: 'SN-ALT-2026-001',
          installedDate: rel('2026-01-15'), lifeUsed: 4000, lifeTotal: 40000, description: 'Brushless synchronous alternator.',
          children: [
            part('AVR', 'AVR-001', 'board', {
              model: 'R450', manufacturer: 'Leroy-Somer', partNumber: 'R450-A', serialNumber: 'SN-AVR-2026-001',
              installedDate: rel('2026-01-15'), description: 'Automatic voltage regulator.',
            }),
          ],
        }),
        part('Cooling System', 'CLS-001', 'cooling', {
          manufacturer: 'Meridian Power', installedDate: rel('2026-01-15'), description: 'Engine cooling circuit.',
          children: [
            part('Radiator', 'RAD-001', 'radiator', {
              model: 'MP-RD250', manufacturer: 'Meridian Power', partNumber: '245-7590', serialNumber: 'SN-RAD-2026-001',
              installedDate: rel('2026-01-15'), lifeUsed: 4000, lifeTotal: 20000, description: 'Engine-mounted radiator core.',
            }),
            part('Cooling Fan', 'FAN-001', 'fan', {
              model: 'MP-FN250', manufacturer: 'Meridian Power', partNumber: '361-4511', serialNumber: 'SN-FAN-2026-001',
              installedDate: rel('2026-01-15'), lifeUsed: 4000, lifeTotal: 15000, description: 'Pusher fan for the radiator.',
            }),
          ],
        }),
        part('Control System', 'CTL-001', 'control', {
          installedDate: rel('2026-01-15'), description: 'Generator control and protection.',
          children: [
            part('Control Panel', 'CP-001', 'panel', {
              model: 'EMCP 4.2B', manufacturer: 'Meridian Power', partNumber: '533-0371', serialNumber: 'SN-CP-2026-001',
              installedDate: rel('2026-01-15'), description: 'Operator control panel.',
            }),
            part('Controller Module', 'CM-001', 'cpu', {
              model: 'ECM-A4', manufacturer: 'Meridian Power', partNumber: '548-4207', serialNumber: 'SN-CM-2026-001',
              installedDate: rel('2026-01-15'), description: 'Engine control module.',
            }),
            part('Battery', 'BAT-001', 'battery', {
              model: '12V 100Ah', manufacturer: 'Varta', partNumber: '600-123', serialNumber: 'SN-BAT-2026-001',
              installedDate: rel('2026-01-15'), expectedReplacement: rel('2028-01-15'), lifeUsed: 9, lifeTotal: 24, lifeUnit: 'months',
              status: 'Needs Replacement', description: 'Lead-acid starter battery.',
            }),
          ],
        }),
        part('Enclosure', 'ENC-001', 'enclosure', {
          model: 'SA-250', manufacturer: 'Meridian Power', installedDate: rel('2026-01-15'), description: 'Sound-attenuated weatherproof enclosure.',
        }),
      ],
    },
    {
      name: 'HVAC Chiller 120 TR',
      tag: 'AST-0004',
      type: 'Chiller',
      model: 'VC-120X',
      manufacturer: 'Vertex Climate',
      location: 'Riverside Plant - Production Block 1',
      area: 'Roof',
      custodian: 'Isha Verma',
      status: 'Active',
      icon: 'cooling',
      components: [
        part('Compressor', 'CMP-112', 'engine', {
          model: 'CVHF-350', manufacturer: 'Vertex Climate', partNumber: 'CMP-350', serialNumber: 'SN-CMP-2025-112',
          installedDate: rel('2025-06-01'), lifeUsed: 9800, lifeTotal: 60000, description: 'Centrifugal compressor.',
        }),
        part('Condenser Fan', 'CFN-112', 'fan', {
          model: 'CF-900', manufacturer: 'Ziehl-Abegg', installedDate: rel('2025-06-01'), lifeUsed: 9800, lifeTotal: 30000,
          description: 'Air-cooled condenser fan.',
        }),
        part('Chilled Water Pump', 'CWP-112', 'oil', {
          model: 'NBG-125', manufacturer: 'Grundfos', installedDate: rel('2025-06-01'), status: 'Under Maintenance',
          description: 'Primary chilled water circulation pump.',
        }),
      ],
    },
    {
      name: 'UPS 100 kVA',
      tag: 'AST-0011',
      type: 'UPS',
      model: 'Galaxy VS',
      manufacturer: 'Altair Controls',
      location: 'Riverside Plant - Production Block 1',
      area: 'DC Room',
      custodian: 'Sanjay Patil',
      status: 'Active',
      icon: 'battery',
      components: [
        part('Battery String A', 'BSA-078', 'battery', {
          model: 'VRLA 12V 9Ah', manufacturer: 'CSB', installedDate: rel('2024-03-10'), expectedReplacement: rel('2028-03-10'),
          lifeUsed: 31, lifeTotal: 48, lifeUnit: 'months', description: '40-block VRLA battery string.',
        }),
        part('Power Module', 'PM-078', 'board', {
          model: 'GVSPM50KB', manufacturer: 'Altair Controls', installedDate: rel('2024-03-10'), description: '50 kW power module.',
        }),
      ],
    },
  ];
}

/** The three sample assets that have recorded components: the first generator, chiller and UPS of the shared register. */
function buildMockAssets(): AssetRecord[] {
  return mockOnly(
    () =>
      buildRawAssets().flatMap((raw, i) => {
        const a = SAMPLE_ASSETS.find((x) => x.typeKey === ['gen', 'chl', 'ups'][i] && x.status === 'Active');
        return a ? [{ ...raw, name: a.name, tag: a.tag, model: a.model, manufacturer: a.manufacturer, location: `${a.siteName} - ${a.building}`, area: a.zone, custodian: a.custodian }] : [];
      }),
    [] as AssetRecord[],
  );
}

/**
 * Components of every asset, shared by the Components page and the asset Maintenance / Service History tabs so
 * both show the same parts and records. DEMO MODE: kept in memory for the session.
 */
const SHARED_ASSETS = buildMockAssets();

/** The asset's top-level components (assemblies hold their parts in `children`); empty when none are recorded. */
export function componentTreeOf(tag: string): AssetComponent[] {
  return SHARED_ASSETS.find((a) => a.tag === tag)?.components ?? [];
}

/** The asset's components, assemblies followed by their parts; empty when none are recorded. */
export function componentsOf(tag: string): AssetComponent[] {
  const flat = (list: AssetComponent[]): AssetComponent[] => list.flatMap((c) => [c, ...flat(c.children)]);
  return flat(componentTreeOf(tag));
}

/** Icon of each component kind (AssetComponent['icon']). */
export const COMPONENT_ICONS = {
  generator: Zap,
  engine: Settings,
  filter: Cylinder,
  fuel: Fuel,
  oil: Droplets,
  turbo: Fan,
  alternator: CircleGauge,
  board: CircuitBoard,
  cooling: Snowflake,
  radiator: Waves,
  fan: Wind,
  control: Gauge,
  panel: Thermometer,
  cpu: Cpu,
  battery: Battery,
  enclosure: Box,
  cable: Cable,
  generic: Cog,
  structure: FolderTree,
};

const EMPTY_FORM: ComponentForm = {
  name: '',
  tag: '',
  model: '',
  manufacturer: '',
  partNumber: '',
  serialNumber: '',
  installedDate: '',
  expectedReplacement: '',
  lifeUsed: 0,
  lifeTotal: 0,
  lifeUnit: 'hrs',
  status: 'Active',
  description: '',
  parentId: null,
};

const NOW = new Date();
const TODAY_ISO = `${NOW.getFullYear()}-${String(NOW.getMonth() + 1).padStart(2, '0')}-${String(NOW.getDate()).padStart(2, '0')}`;

@Component({
  selector: 'app-asset-components',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, ComponentMaintenance, ComponentServiceHistory, ComponentDocuments, ComponentAttachments, ComponentOverview],
  templateUrl: './asset-components.html',
  styleUrls: ['./asset-components.css', './asset-components-ext.css'],
})
export class AssetComponents {
  readonly icons = {
    ArrowLeft, ChevronDown, ChevronLeft, ChevronRight, CirclePlus, EllipsisVertical, Eye, FileText, History, Inbox, Paperclip,
    Plus, Puzzle, Replace, Search, SquarePen, Trash2, Wrench, X, ComponentIcon,
  };

  // ===== Entity classification + data sources (review 4.6) =====
  readonly entityTypes = ENTITY_TYPES;
  readonly dataSources = DATA_SOURCES;
  entityLegendOpen = true;

  // ===== Replace Component workflow (Maintenance + Inventory) =====
  readonly spareParts: SparePart[] = SPARE_PARTS;
  readonly workOrders: WorkOrderRef[] = WORK_ORDERS;
  readonly replaceReasons = REPLACEMENT_REASONS;
  replaceTarget: AssetComponent | null = null;
  replaceForm = { reason: REPLACEMENT_REASONS[0], removalDate: '', newSerial: '', sparePartCode: '', workOrderId: '', labourCost: 0, resetWarranty: true, warrantyMonths: 12 };
  replaceSubmitted = false;

  readonly componentIcons = COMPONENT_ICONS;

  readonly tabs: { key: AssetTab; label: string; icon: typeof CirclePlus }[] = [
    { key: 'overview', label: 'Overview', icon: CirclePlus },
    { key: 'components', label: 'Components', icon: Puzzle },
    { key: 'maintenance', label: 'Maintenance', icon: Wrench },
    { key: 'service', label: 'Service History', icon: History },
    { key: 'documents', label: 'Documents', icon: FileText },
    { key: 'attachments', label: 'Attachments', icon: Paperclip },
  ];

  readonly statusOptions: ComponentStatus[] = ['Active', 'Under Maintenance', 'Needs Replacement', 'Inactive'];
  readonly pageSizeOptions = [10, 25, 50];

  assets: AssetRecord[] = SHARED_ASSETS;
  assetTag: string;
  activeTab: AssetTab = 'components';

  expanded = new Set<number>();
  /** Tree node whose children fill the table; null means the asset itself (top-level components). */
  groupId: number | null = null;
  /** Component shown in the details panel. */
  detailId: number | null = null;
  /** Component the component-level tabs (Maintenance, Service History, Documents, Attachments) are showing. */
  focusId: number | null = null;

  search = '';
  statusFilter: '' | ComponentStatus = '';
  page = 1;
  pageSize = 10;
  checked = new Set<number>();
  openMenu: number | null = null;

  formOpen = false;
  editing: AssetComponent | null = null;
  form: ComponentForm = { ...EMPTY_FORM };
  formSubmitted = false;

  /** "Add Structure" popup */
  structureOpen = false;
  structureForm: { name: string; parentId: number | null; linkedId: number | null; description: string } = { name: '', parentId: null, linkedId: null, description: '' };
  structureSubmitted = false;

  deleteTarget: AssetComponent | null = null;

  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor(
    private readonly router: Router,
    route: ActivatedRoute,
  ) {
    const requested = route.snapshot.queryParamMap.get('tag');
    this.assetTag = this.assets.some((a) => a.tag === requested) ? requested! : this.assets[0].tag;
    this.resetSelection();
  }

  // ===== Asset =====

  get asset(): AssetRecord {
    return this.assets.find((a) => a.tag === this.assetTag) ?? this.assets[0];
  }

  onAssetChange(): void {
    this.router.navigate([], { queryParams: { tag: this.assetTag }, replaceUrl: true });
    this.resetSelection();
  }

  /** Opens the first assembly and shows its first part, as in the design. */
  private resetSelection(): void {
    this.expanded.clear();
    this.checked.clear();
    this.search = '';
    this.statusFilter = '';
    this.page = 1;
    const firstGroup = this.asset.components.find((c) => c.children.length);
    this.asset.components.filter((c) => c.children.length).forEach((c) => {
      if (c === firstGroup || c.icon === 'control') this.expanded.add(c.id);
    });
    this.groupId = firstGroup?.id ?? null;
    this.detailId = firstGroup?.children[0]?.id ?? this.asset.components[0]?.id ?? null;
    this.focusId = firstGroup?.id ?? this.detailId;
  }

  // ===== Tabs =====

  /**
   * Header text for every tab except Components. `scope` says whether the tab summarises the whole
   * asset or works on one component at a time (those show the component picker in the summary card).
   */
  private readonly tabMetas: Partial<Record<AssetTab, TabMeta>> = {
    overview: { title: 'Overview', subtitle: 'View component structure, health, and key details for the selected asset', scope: 'asset' },
    maintenance: { title: 'Maintenance', subtitle: 'Manage maintenance activities, schedules and history for asset components', scope: 'component' },
    service: { title: 'Service History', subtitle: 'View and manage service history for asset components', scope: 'component' },
    documents: { title: 'Documents', subtitle: 'Manage documents related to asset components', scope: 'component' },
    attachments: { title: 'Attachments', subtitle: 'Manage files, images and other attachments for asset components', scope: 'component' },
  };

  get tabMeta(): TabMeta | null {
    return this.tabMetas[this.activeTab] ?? null;
  }

  get isComponentScoped(): boolean {
    return this.tabMeta?.scope === 'component';
  }

  openTab(tab: AssetTab, focus?: AssetComponent | null): void {
    if (focus) {
      this.focusId = focus.id;
    } else if (this.tabMetas[tab]?.scope === 'component' && this.tabMetas[this.activeTab]?.scope !== 'component') {
      // Component-level tabs follow whatever component was being looked at on the Components tab.
      this.focusId = this.detailId ?? this.groupId ?? this.asset.components[0]?.id ?? null;
    }
    this.openMenu = null;
    this.activeTab = tab;
  }

  /** From the Overview: show a component on the Components tab. */
  showComponent(c: AssetComponent): void {
    this.selectNode(c);
    this.activeTab = 'components';
  }

  /** Bound for child components, so their trees use the same icons as this page. */
  readonly iconForFn = (c: AssetComponent) => this.iconFor(c);

  get focusComponent(): AssetComponent | null {
    return this.find(this.focusId) ?? this.asset.components[0] ?? null;
  }

  /** Every component on the asset, indented by depth, for the Maintenance tab's component picker. */
  get componentOptions(): { id: number; label: string }[] {
    const out: { id: number; label: string }[] = [];
    const visit = (nodes: AssetComponent[], depth: number) => {
      for (const n of nodes) {
        out.push({ id: n.id, label: `${'   '.repeat(depth)}${n.name} (${n.tag})` });
        visit(n.children, depth + 1);
      }
    };
    visit(this.asset.components, 0);
    return out;
  }

  /** Opens the Components tab with the maintenance component selected. */
  viewComponentDetails(): void {
    const c = this.focusComponent;
    if (c) this.selectNode(c);
    this.activeTab = 'components';
  }

  viewAssetDetails(): void {
    this.router.navigate(['/assets/list'], { queryParams: { tag: this.asset.tag } });
  }

  // ===== Tree helpers =====

  private walk(nodes: AssetComponent[], fn: (n: AssetComponent, parent: AssetComponent | null) => void, parent: AssetComponent | null = null): void {
    for (const n of nodes) {
      fn(n, parent);
      this.walk(n.children, fn, n);
    }
  }

  find(id: number | null): AssetComponent | null {
    if (id === null) return null;
    let found: AssetComponent | null = null;
    this.walk(this.asset.components, (n) => {
      if (n.id === id) found = n;
    });
    return found;
  }

  parentOf(id: number): AssetComponent | null {
    let parent: AssetComponent | null = null;
    this.walk(this.asset.components, (n, p) => {
      if (n.id === id) parent = p;
    });
    return parent;
  }

  private isInSubtree(candidate: AssetComponent, ancestor: AssetComponent): boolean {
    let inside = false;
    this.walk([ancestor], (n) => {
      if (n.id === candidate.id) inside = true;
    });
    return inside;
  }

  get totalComponents(): number {
    let count = 0;
    this.walk(this.asset.components, () => count++);
    return count;
  }

  // ===== Tree interaction =====

  toggleExpand(n: AssetComponent, event?: Event): void {
    event?.stopPropagation();
    if (this.expanded.has(n.id)) this.expanded.delete(n.id);
    else this.expanded.add(n.id);
  }

  /** Assemblies open in the table; single parts are shown in the table of their parent. */
  selectNode(n: AssetComponent | null): void {
    this.openMenu = null;
    this.checked.clear();
    this.search = '';
    this.statusFilter = '';
    this.page = 1;
    if (!n) {
      this.groupId = null;
      this.detailId = null;
      return;
    }
    if (n.children.length) {
      this.groupId = n.id;
      this.expanded.add(n.id);
    } else {
      this.groupId = this.parentOf(n.id)?.id ?? null;
    }
    this.detailId = n.id;
  }

  get group(): AssetComponent | null {
    return this.find(this.groupId);
  }

  get detail(): AssetComponent | null {
    return this.find(this.detailId);
  }

  // ===== Table =====

  get groupChildren(): AssetComponent[] {
    return this.group ? this.group.children : this.asset.components;
  }

  get filtered(): AssetComponent[] {
    const q = this.search.trim().toLowerCase();
    return this.groupChildren.filter(
      (c) =>
        (!q || [c.name, c.tag, c.model, c.manufacturer, c.partNumber, c.serialNumber].some((v) => v.toLowerCase().includes(q))) &&
        (!this.statusFilter || c.status === this.statusFilter),
    );
  }

  get totalPages(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  get currentPage(): number {
    return Math.min(this.page, this.totalPages);
  }

  get pageRows(): AssetComponent[] {
    const start = (this.currentPage - 1) * this.pageSize;
    return this.filtered.slice(start, start + this.pageSize);
  }

  get rangeStart(): number {
    return this.filtered.length ? (this.currentPage - 1) * this.pageSize + 1 : 0;
  }

  get rangeEnd(): number {
    return Math.min(this.currentPage * this.pageSize, this.filtered.length);
  }

  get pageList(): number[] {
    return Array.from({ length: this.totalPages }, (_, i) => i + 1);
  }

  goToPage(p: number): void {
    if (p >= 1 && p <= this.totalPages) this.page = p;
  }

  onFilterChange(): void {
    this.page = 1;
  }

  get allChecked(): boolean {
    return this.pageRows.length > 0 && this.pageRows.every((r) => this.checked.has(r.id));
  }

  get someChecked(): boolean {
    return !this.allChecked && this.pageRows.some((r) => this.checked.has(r.id));
  }

  toggleAll(): void {
    const on = !this.allChecked;
    this.pageRows.forEach((r) => (on ? this.checked.add(r.id) : this.checked.delete(r.id)));
  }

  toggleRow(id: number): void {
    if (this.checked.has(id)) this.checked.delete(id);
    else this.checked.add(id);
  }

  setStatusForChecked(status: ComponentStatus): void {
    const rows = this.groupChildren.filter((c) => this.checked.has(c.id));
    rows.forEach((c) => (c.status = status));
    this.checked.clear();
    this.showToast(`${rows.length} component${rows.length === 1 ? '' : 's'} marked ${status.toLowerCase()}.`);
  }

  setStatus(c: AssetComponent, status: ComponentStatus): void {
    this.openMenu = null;
    c.status = status;
    this.showToast(`${c.name} marked ${status.toLowerCase()}.`);
  }

  // ===== Display helpers =====

  iconFor(c: AssetComponent) {
    return this.componentIcons[c.icon];
  }

  statusClass(status: string): string {
    return 'status--' + status.toLowerCase().replace(/\s+/g, '-');
  }

  lifePercent(c: AssetComponent): number {
    return c.lifeTotal ? Math.min(100, Math.round((c.lifeUsed / c.lifeTotal) * 100)) : 0;
  }

  lifeLevel(c: AssetComponent): 'ok' | 'warn' | 'bad' {
    const p = this.lifePercent(c);
    return p >= 90 ? 'bad' : p >= 70 ? 'warn' : 'ok';
  }

  isReplacementDue(c: AssetComponent): boolean {
    return !!c.expectedReplacement && c.expectedReplacement <= TODAY_ISO;
  }

  // ===== Menus =====

  toggleMenu(id: number, event: MouseEvent): void {
    event.stopPropagation();
    this.openMenu = this.openMenu === id ? null : id;
  }

  @HostListener('document:click')
  closeMenu(): void {
    this.openMenu = null;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    this.openMenu = null;
    this.formOpen = false;
    this.structureOpen = false;
    this.deleteTarget = null;
    this.replaceTarget = null;
  }

  // ===== 4.6 fields =====

  entityOf(c: AssetComponent): EntityKind | 'Structure' {
    return c.structure ? 'Structure' : c.entity ?? 'Installed Component';
  }

  warrantyOf(c: AssetComponent): string {
    if (c.warrantyExpiry) return c.warrantyExpiry;
    if (!c.installedDate) return '';
    const d = new Date(c.installedDate + 'T00:00:00');
    d.setFullYear(d.getFullYear() + 2);
    return this.iso(d);
  }

  isWarrantyExpired(c: AssetComponent): boolean {
    const w = this.warrantyOf(c);
    return !!w && w < TODAY_ISO;
  }

  /** Physical condition from life used (Good / Fair / Poor). */
  conditionOf(c: AssetComponent): 'Good' | 'Fair' | 'Poor' | '–' {
    if (!c.lifeTotal) return '–';
    const p = this.lifePercent(c);
    return p >= 90 ? 'Poor' : p >= 70 ? 'Fair' : 'Good';
  }

  serviceCount(c: AssetComponent): number {
    return c.serviceHistory?.length ?? 0;
  }

  private iso(d: Date): string {
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  // ===== Replace Component =====

  openReplace(c: AssetComponent | null = this.detail): void {
    this.openMenu = null;
    if (!c || c.structure) return;
    this.replaceTarget = c;
    const match = this.spareParts.find((s) => s.partNumber === c.partNumber && s.stock > 0);
    const wo = this.workOrdersFor[0];
    this.replaceForm = {
      reason: this.isReplacementDue(c) || this.lifePercent(c) >= 90 ? REPLACEMENT_REASONS[0] : REPLACEMENT_REASONS[2],
      removalDate: TODAY_ISO,
      newSerial: '',
      sparePartCode: match?.code ?? '',
      workOrderId: wo?.id ?? '',
      labourCost: 45,
      resetWarranty: true,
      warrantyMonths: 12,
    };
    this.replaceSubmitted = false;
  }

  /** Spare parts for the component: matching part number first. */
  get replaceParts(): SparePart[] {
    const pn = this.replaceTarget?.partNumber ?? '';
    return [...this.spareParts].sort((a, b) => Number(b.partNumber === pn) - Number(a.partNumber === pn));
  }

  get workOrdersFor(): WorkOrderRef[] {
    return this.workOrders.filter((w) => w.assetTag === this.asset.tag);
  }

  get replacePart(): SparePart | null {
    return this.spareParts.find((s) => s.code === this.replaceForm.sparePartCode) ?? null;
  }

  get replaceTotalCost(): number {
    return (this.replacePart?.unitCost ?? 0) + (Number(this.replaceForm.labourCost) || 0);
  }

  get replaceWarrantyExpiry(): string {
    const f = this.replaceForm;
    if (!f.resetWarranty || !f.removalDate) return this.replaceTarget ? this.warrantyOf(this.replaceTarget) : '';
    const d = new Date(f.removalDate + 'T00:00:00');
    d.setMonth(d.getMonth() + (Number(f.warrantyMonths) || 0));
    return this.iso(d);
  }

  isSerialTaken(serial: string): boolean {
    const s = serial.trim().toUpperCase();
    if (!s) return false;
    let taken = false;
    this.walk(this.asset.components, (n) => {
      if (n.serialNumber.toUpperCase() === s) taken = true;
    });
    return taken;
  }

  get replaceValid(): boolean {
    const f = this.replaceForm;
    const part = this.replacePart;
    return !!f.newSerial.trim() && !this.isSerialTaken(f.newSerial) && !!part && part.stock > 0 && !!f.workOrderId && !!f.removalDate;
  }

  confirmReplace(): void {
    this.replaceSubmitted = true;
    const c = this.replaceTarget;
    const part = this.replacePart;
    if (!c || !part || !this.replaceValid) return;
    const f = this.replaceForm;
    const newSerial = f.newSerial.trim().toUpperCase();
    const warranty = this.replaceWarrantyExpiry;
    const labour = Number(f.labourCost) || 0;
    const entry: ComponentReplacement = {
      date: f.removalDate,
      action: 'Replaced',
      removedSerial: c.serialNumber || '–',
      newSerial,
      reason: f.reason,
      sparePart: `${part.code} ${part.name}`,
      workOrder: f.workOrderId,
      partCost: part.unitCost,
      labourCost: labour,
      warrantyExpiry: warranty,
      by: 'You',
    };
    c.replacements = [entry, ...(c.replacements ?? [])];
    // Inventory: one unit issued against the work order
    part.stock -= 1;
    // Maintenance: corrective record (cost on the work order) in the component's service history
    c.serviceHistory ??= buildMockServiceHistory(c);
    c.serviceHistory.unshift({
      id: Date.now(),
      reference: f.workOrderId,
      date: f.removalDate,
      nextDue: '',
      type: 'Corrective',
      description: `Component replaced (${f.reason.toLowerCase()}): ${entry.removedSerial} → ${newSerial}`,
      performedBy: 'In-house Maintenance',
      technician: 'You',
      location: '',
      startTime: '',
      endTime: '',
      runningHours: null,
      status: 'Completed',
      remarks: `Spare part ${part.code} issued from Inventory (${part.store}).`,
      workPerformed: [`Removed ${c.name} serial ${entry.removedSerial}`, `Installed new unit serial ${newSerial}`],
      parts: [{ id: Date.now() + 1, name: part.name, partNumber: part.partNumber, quantity: 1, unitCost: part.unitCost }],
      labourCost: labour,
      otherCost: 0,
      documents: [],
      health: 'Good',
      healthScore: 100,
      reminder: '',
    });
    // The component itself: new unit, life and warranty reset
    c.removalDate = f.removalDate;
    c.serialNumber = newSerial;
    c.installedDate = f.removalDate;
    c.lifeUsed = 0;
    c.status = 'Active';
    if (f.resetWarranty) c.warrantyExpiry = warranty;
    if (c.expectedReplacement && c.expectedReplacement <= f.removalDate) c.expectedReplacement = '';
    this.detailId = c.id;
    this.replaceTarget = null;
    this.showToast(`${c.name} replaced. ${part.code} stock now ${part.stock}; cost ${this.money(part.unitCost + labour)} booked to ${f.workOrderId}.`);
  }

  money(v: number): string {
    return '$' + v.toLocaleString('en-US');
  }

  // ===== Add / edit =====

  /** Every component as an indented list for the "Parent Component" picker. */
  get parentOptions(): { id: number; label: string }[] {
    const out: { id: number; label: string }[] = [];
    const visit = (nodes: AssetComponent[], depth: number) => {
      for (const n of nodes) {
        if (this.editing && this.isInSubtree(n, this.editing)) continue;
        out.push({ id: n.id, label: `${'   '.repeat(depth)}${n.name}` });
        visit(n.children, depth + 1);
      }
    };
    visit(this.asset.components, 0);
    return out;
  }

  openAdd(): void {
    this.openMenu = null;
    this.editing = null;
    this.form = { ...EMPTY_FORM, parentId: this.groupId, manufacturer: this.asset.manufacturer, installedDate: TODAY_ISO };
    this.formSubmitted = false;
    this.formOpen = true;
  }

  openEdit(c: AssetComponent | null = this.detail): void {
    this.openMenu = null;
    if (!c) return;
    this.editing = c;
    this.form = {
      name: c.name,
      tag: c.tag,
      model: c.model,
      manufacturer: c.manufacturer,
      partNumber: c.partNumber,
      serialNumber: c.serialNumber,
      installedDate: c.installedDate,
      expectedReplacement: c.expectedReplacement,
      lifeUsed: c.lifeUsed,
      lifeTotal: c.lifeTotal,
      lifeUnit: c.lifeUnit,
      status: c.status,
      description: c.description,
      parentId: this.parentOf(c.id)?.id ?? null,
    };
    this.formSubmitted = false;
    this.formOpen = true;
  }

  isTagTaken(tag: string): boolean {
    const t = tag.trim().toUpperCase();
    if (!t) return false;
    let taken = false;
    this.walk(this.asset.components, (n) => {
      if (n !== this.editing && n.tag.toUpperCase() === t) taken = true;
    });
    return taken;
  }

  get lifeInvalid(): boolean {
    return this.form.lifeUsed < 0 || this.form.lifeTotal < 0 || (this.form.lifeTotal > 0 && this.form.lifeUsed > this.form.lifeTotal);
  }

  get datesInvalid(): boolean {
    return !!this.form.installedDate && !!this.form.expectedReplacement && this.form.expectedReplacement < this.form.installedDate;
  }

  saveForm(): void {
    this.formSubmitted = true;
    const f = this.form;
    if (!f.name.trim() || (!f.tag.trim() && !this.editing?.structure) || this.isTagTaken(f.tag) || this.lifeInvalid || this.datesInvalid) return;

    const { parentId, ...rest } = f;
    const values = {
      ...rest,
      name: f.name.trim(),
      tag: f.tag.trim().toUpperCase(),
      model: f.model.trim(),
      manufacturer: f.manufacturer.trim(),
      partNumber: f.partNumber.trim(),
      serialNumber: f.serialNumber.trim(),
      description: f.description.trim(),
      lifeUsed: Number(f.lifeUsed) || 0,
      lifeTotal: Number(f.lifeTotal) || 0,
    };
    const parent = this.find(parentId);
    const siblings = parent ? parent.children : this.asset.components;

    if (this.editing) {
      const c = this.editing;
      Object.assign(c, values);
      const currentParent = this.parentOf(c.id);
      if ((currentParent?.id ?? null) !== (parent?.id ?? null)) {
        const from = currentParent ? currentParent.children : this.asset.components;
        from.splice(from.indexOf(c), 1);
        siblings.push(c);
      }
      this.showToast(`${c.name} updated.`);
    } else {
      const created: AssetComponent = { id: nextId++, ...values, icon: this.guessIcon(values.name), children: [] };
      siblings.push(created);
      this.detailId = created.id;
      this.showToast(`${created.name} added${parent ? ` to ${parent.name}` : ''}.`);
    }
    if (parent) this.expanded.add(parent.id);
    this.groupId = parent?.id ?? null;
    this.formOpen = false;
  }

  private guessIcon(name: string): AssetComponent['icon'] {
    const n = name.toLowerCase();
    if (n.includes('fuel')) return 'fuel';
    if (n.includes('oil') || n.includes('pump')) return 'oil';
    if (n.includes('filter')) return 'filter';
    if (n.includes('battery')) return 'battery';
    if (n.includes('fan')) return 'fan';
    if (n.includes('radiator')) return 'radiator';
    if (n.includes('panel')) return 'panel';
    if (n.includes('module') || n.includes('controller')) return 'cpu';
    if (n.includes('cable') || n.includes('wiring')) return 'cable';
    return 'generic';
  }

  // ===== Add structure =====

  openAddStructure(): void {
    this.openMenu = null;
    this.editing = null;
    this.structureForm = { name: '', parentId: this.groupId, linkedId: null, description: '' };
    this.structureSubmitted = false;
    this.structureOpen = true;
  }

  /** Components (not structure nodes) that can be placed under the new structure. */
  get linkOptions(): { id: number; label: string }[] {
    const out: { id: number; label: string }[] = [];
    this.walk(this.asset.components, (c) => {
      if (!c.structure) out.push({ id: c.id, label: c.tag ? `${c.name} (${c.tag})` : c.name });
    });
    return out;
  }

  /** The linked component can't be the chosen parent or sit above it (it moves under the new structure). */
  get structureLinkInvalid(): boolean {
    const linked = this.find(this.structureForm.linkedId);
    const parent = this.find(this.structureForm.parentId);
    return !!linked && !!parent && this.isInSubtree(parent, linked);
  }

  saveStructure(): void {
    this.structureSubmitted = true;
    const f = this.structureForm;
    const name = f.name.trim();
    if (!name || this.structureLinkInvalid) return;

    const parent = this.find(f.parentId);
    const siblings = parent ? parent.children : this.asset.components;
    const created: AssetComponent = {
      ...EMPTY_FORM,
      id: nextId++,
      name,
      description: f.description.trim(),
      icon: 'structure',
      structure: true,
      children: [],
    };
    delete (created as Partial<ComponentForm>).parentId;
    siblings.push(created);

    // The linked component moves under the new structure node.
    const linked = this.find(f.linkedId);
    if (linked) {
      const from = this.parentOf(linked.id)?.children ?? this.asset.components;
      from.splice(from.indexOf(linked), 1);
      created.children.push(linked);
      this.expanded.add(created.id);
    }

    if (parent) this.expanded.add(parent.id);
    this.groupId = created.id;
    this.detailId = null;
    this.structureOpen = false;
    this.showToast(`${name} added${parent ? ` to ${parent.name}` : ''}.`);
  }

  // ===== Remove =====

  askDelete(c: AssetComponent): void {
    this.openMenu = null;
    this.deleteTarget = c;
  }

  confirmDelete(): void {
    const c = this.deleteTarget;
    if (!c) return;
    const parent = this.parentOf(c.id);
    const siblings = parent ? parent.children : this.asset.components;
    siblings.splice(siblings.indexOf(c), 1);
    this.checked.delete(c.id);
    // Fall back to the parent if the removed branch held the current selection.
    if (this.find(this.groupId) === null) this.groupId = parent?.id ?? null;
    if (this.find(this.detailId) === null) this.detailId = null;
    this.deleteTarget = null;
    this.showToast(`${c.name} removed.`);
  }

  // ===== Component Structure =====

  loadStructure(): void {
    const assetId = this.asset.assetRegistrationId;
    if (!assetId) return;
    this.api.listStructure(assetId).subscribe({
      next: (dtos) => {
        if (this.asset.assetRegistrationId === assetId) this.structure = buildStructure(dtos);
      },
      error: () => (this.structure = []),
    });
  }

  /** Parent choices: every node with its path, except the node being edited and the nodes under it. */
  get structureParentOptions(): { id: string; label: string }[] {
    const out: { id: string; label: string }[] = [];
    const visit = (list: StructureNode[], depth: number) =>
      list.forEach((n) => {
        if (n.dto.id === this.structureEditing?.id) return;
        out.push({ id: n.dto.id, label: `${'\u2014 '.repeat(depth)}${n.dto.name}` });
        visit(n.children, depth + 1);
      });
    visit(this.structure, 0);
    return out;
  }

  /** This asset's components, for the Linked Component list. */
  get structureComponentOptions(): { id: string; label: string }[] {
    const out: { id: string; label: string }[] = [];
    this.walk(this.asset.components, (c) => c.apiId && out.push({ id: c.apiId, label: `${c.name} (${c.tag})` }));
    return out;
  }

  openAddStructure(): void {
    this.openMenu = null;
    this.structureEditing = null;
    this.structureForm = { ...EMPTY_STRUCTURE_FORM };
    this.structureSubmitted = false;
    this.structureError = '';
    this.structureFormOpen = true;
  }

  openEditStructure(n: StructureNode, event?: Event): void {
    event?.stopPropagation();
    this.structureEditing = n.dto;
    this.structureForm = {
      name: n.dto.name,
      parentId: n.dto.parentNodeId,
      linkedComponentId: n.dto.linkedComponentId,
      description: n.dto.description ?? '',
    };
    this.structureSubmitted = false;
    this.structureError = '';
    this.structureFormOpen = true;
  }

  saveStructure(): void {
    this.structureSubmitted = true;
    const f = this.structureForm;
    if (!f.name.trim() || this.saving) return;
    const assetId = this.asset.assetRegistrationId;
    const body = {
      name: f.name.trim(),
      parentNodeId: f.parentId || null,
      linkedComponentId: f.linkedComponentId || null,
      description: f.description.trim() || null,
    };
    const editing = this.structureEditing;
    this.saving = true;
    this.structureError = '';
    (editing ? this.api.updateStructureNode(assetId, editing.id, body) : this.api.createStructureNode(assetId, body)).subscribe({
      next: () => {
        this.saving = false;
        this.structureFormOpen = false;
        this.loadStructure();
        this.showToast(editing ? `${body.name} updated.` : `${body.name} added to the structure.`);
      },
      error: (err) => {
        this.saving = false;
        this.structureError = apiErrorMessage(err, 'Could not save the structure node.');
      },
    });
  }

  askDeleteStructure(n: StructureNode, event?: Event): void {
    event?.stopPropagation();
    this.structureDeleteTarget = n;
  }

  confirmDeleteStructure(): void {
    const n = this.structureDeleteTarget;
    if (!n || this.saving) return;
    this.saving = true;
    this.api.deleteStructureNode(this.asset.assetRegistrationId, n.dto.id).subscribe({
      next: () => {
        this.saving = false;
        this.structureDeleteTarget = null;
        this.loadStructure();
        this.showToast(`${n.dto.name} removed from the structure.`);
      },
      error: (err) => {
        this.saving = false;
        this.structureDeleteTarget = null;
        this.showToast(apiErrorMessage(err, `Could not remove ${n.dto.name}.`));
      },
    });
  }

  /** Clicking a structure node (or its linked-component badge) opens the linked component. */
  selectStructure(n: StructureNode, event?: Event): void {
    event?.stopPropagation();
    const linked = this.linkedComponent(n);
    if (linked) this.selectNode(linked);
  }

  isStructureSelected(n: StructureNode): boolean {
    const linked = this.linkedComponent(n);
    return !!linked && linked.id === this.detailId;
  }

  private linkedComponent(n: StructureNode): AssetComponent | null {
    let linked: AssetComponent | null = null;
    if (n.dto.linkedComponentId) this.walk(this.asset.components, (c) => (c.apiId === n.dto.linkedComponentId ? (linked = c) : undefined));
    return linked;
  }

  trackByStructure(_: number, n: StructureNode): string {
    return n.dto.id;
  }

  countDescendants(c: AssetComponent): number {
    let count = -1;
    this.walk([c], () => count++);
    return count;
  }

  trackById(_: number, c: AssetComponent): number {
    return c.id;
  }

  private showToast(message: string): void {
    // shared toast: durations, hover-pause and close button live in shared-ui (toast.ts)
    pushToast(message);
  }
}
