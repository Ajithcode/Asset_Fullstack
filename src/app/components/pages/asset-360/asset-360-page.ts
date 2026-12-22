import { Component, HostListener, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import {
  Activity,
  ArrowLeft,
  ArrowLeftRight,
  ArrowRight,
  Bell,
  BookOpen,
  Calculator,
  Calendar,
  Camera,
  CalendarClock,
  Check,
  ChevronRight,
  CircleCheck,
  CircleX,
  CircleDollarSign,
  ClipboardCheck,
  ClipboardList,
  Clock,
  Cpu,
  Ellipsis,
  FileText,
  Folder,
  Gauge,
  HardDrive,
  HeartPulse,
  History,
  House,
  Image,
  Info,
  LayoutGrid,
  Layers,
  ListTree,
  LucideAngularModule,
  LucideIconData,
  MapPin,
  Maximize2,
  Move,
  Package,
  Pencil,
  Radio,
  RefreshCw,
  ScanLine,
  Search,
  ShieldCheck,
  ShieldAlert,
  Share2,
  Signal,
  SlidersHorizontal,
  Tag,
  TrendingDown,
  TriangleAlert,
  Upload,
  UserRound,
  Users,
  Wrench,
  Zap
} from 'lucide-angular';
import { ASSET_RECORDS, TODAY } from 'shared-ui';
import { ACTIVITY_COLORS, ActivityDay, ActivityType, Asset360Activity, buildAsset360Activity, Asset360Lifecycle, buildAsset360Lifecycle, Asset360Audit, AuditAction, buildAsset360Audit, Asset360Movement, buildAsset360Movement, Asset360Compliance, buildAsset360Compliance, Asset360Documents, DocCategory, DocFile, buildAsset360Documents, Asset360Warranty, buildAsset360Warranty, Asset360Financial, buildAsset360Financial, Asset360Utilization, buildAsset360Utilization, Asset360Inspection, buildAsset360Inspection, Asset360Iot, Asset360Location, Asset360Maintenance, buildAsset360Maintenance, Asset360Page, PendingRow, TelemetryMetric, buildAsset360Iot, buildAsset360Location, buildAsset360Page } from './asset-360-page.data';
import { Asset360Extra, DATA_SOURCES, buildAsset360Extra } from './asset-360-extra.data';

interface TabLink {
  key: string;
  label: string;
  icon: LucideIconData;
  /** Page holding the full detail; /assets/* pages get ?tag=<asset tag> */
  link?: string;
  withTag?: boolean;
  /** Shown inside this page instead of opening another page */
  inline?: boolean;
}

/**
 * Asset 360° View: one page with everything about a single asset - header with key facts and health, then key
 * information, location, live IoT data, utilization, pending actions, work orders, inspections, financials,
 * warranty, documents and lifecycle. The tabs open the module page that holds each area in full.
 * Opened from the Assets360 side panel (/asset-360/<tag>).
 */
@Component({
  standalone: true,
  selector: 'app-asset-360-page',
  imports: [LucideAngularModule, RouterLink],
  templateUrl: './asset-360-page.html',
  styleUrls: ['./asset-360-page.css', './asset-360-tabs.css', './asset-360-review.css']
})
export class Asset360PageComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  readonly icons = {
    Activity, ArrowLeft, ArrowLeftRight, ArrowRight, Bell, BookOpen, Calculator, Calendar, CalendarClock, Camera, HeartPulse, Image, Layers, ListTree, Package, Share2, SlidersHorizontal, Tag, Users, Check, ChevronRight, CircleCheck, CircleX, CircleDollarSign, ClipboardCheck, ClipboardList,
    Clock, Cpu, Ellipsis, FileText, Folder, Gauge, HardDrive, History, House, Info, LayoutGrid, MapPin, Maximize2, Move, Pencil, Radio, RefreshCw, ScanLine, Search, ShieldCheck,
    ShieldAlert, Signal, TrendingDown, TriangleAlert, Upload, UserRound, Wrench, Zap
  };

  /** Tabs 1-15 follow the owner review (Asset 360° Details); Utilization, Compliance and the Asset Activity Timeline stay after them. */
  readonly tabs: TabLink[] = [
    { key: 'overview', label: 'Overview', icon: LayoutGrid, inline: true },
    { key: 'specs', label: 'Specifications', icon: SlidersHorizontal, inline: true },
    { key: 'location', label: 'Location & Tracking', icon: MapPin, inline: true },
    { key: 'movement', label: 'Assignment & Custody', icon: Users, inline: true },
    { key: 'hierarchy', label: 'Hierarchy & Components', icon: ListTree, inline: true },
    { key: 'relationships', label: 'Relationships', icon: Share2, inline: true },
    { key: 'maintenance', label: 'Maintenance', icon: Wrench, inline: true },
    { key: 'inspection', label: 'Inspection', icon: ClipboardCheck, inline: true },
    { key: 'iot', label: 'Telemetry & Meters', icon: Radio, inline: true },
    { key: 'financial', label: 'Financial', icon: CircleDollarSign, inline: true },
    { key: 'warranty', label: 'Warranty & Contracts', icon: ShieldCheck, inline: true },
    { key: 'documents', label: 'Documents & Images', icon: FileText, inline: true },
    { key: 'health', label: 'Health & Criticality', icon: HeartPulse, inline: true },
    { key: 'audit', label: 'Audit & Verification', icon: ClipboardList, inline: true },
    { key: 'lifecycle', label: 'Lifecycle & Timeline', icon: RefreshCw, inline: true },
    { key: 'utilization', label: 'Utilization', icon: Gauge, inline: true },
    { key: 'compliance', label: 'Compliance', icon: ShieldAlert, inline: true },
    { key: 'activity', label: 'Activity', icon: Activity, inline: true }
  ];

  /** Data source codes legend (FE / LM / BE / FD / EXT) */
  readonly dataSources = DATA_SOURCES;

  readonly pendingIcons: Record<PendingRow['kind'], LucideIconData> = {
    pm: Wrench,
    inspection: ClipboardCheck,
    warranty: ShieldCheck,
    wo: ClipboardList,
    finding: TriangleAlert,
    calibration: Gauge
  };

  private readonly tag = toSignal(this.route.paramMap.pipe(map((p) => p.get('tag') ?? '')), { initialValue: '' });

  readonly page = computed<Asset360Page | null>(() => {
    const asset = ASSET_RECORDS.find((a) => a.tag.toLowerCase() === this.tag().toLowerCase());
    return asset ? buildAsset360Page(asset) : null;
  });

  /** Review additions: state dimensions, owner modules, specs, hierarchy, relationships, health & criticality, roles, tags, meters, images */
  readonly extra = computed<Asset360Extra | null>(() => {
    const p = this.page();
    return p ? buildAsset360Extra(p) : null;
  });

  /** Location data for the Location tab */
  readonly location = computed<Asset360Location | null>(() => {
    const p = this.page();
    return p ? buildAsset360Location(p.asset, p) : null;
  });

  /** Telemetry for the IoT & Telemetry tab */
  readonly iot = computed<Asset360Iot | null>(() => {
    const p = this.page();
    return p ? buildAsset360Iot(p.asset, p) : null;
  });

  /** Metric drawn in the telemetry trend chart */
  readonly metricKey = signal('temp');
  readonly metric = computed<TelemetryMetric | null>(() => {
    const list = this.iot()?.metrics ?? [];
    return list.find((m) => m.key === this.metricKey()) ?? list[0] ?? null;
  });

  /** Maintenance data for the Maintenance tab */
  readonly maintenance = computed<Asset360Maintenance | null>(() => {
    const p = this.page();
    return p ? buildAsset360Maintenance(p.asset, p) : null;
  });

  /** Work order history filter on the Maintenance tab */
  readonly woFilter = signal<'all' | 'PM' | 'Corrective' | 'Breakdown'>('all');
  readonly woRows = computed(() => {
    const f = this.woFilter();
    return (this.maintenance()?.workOrders ?? []).filter((w) => f === 'all' || w.type === f);
  });

  /** Highest monthly cost, for bar heights */
  readonly costMax = computed(() => Math.max(1, ...(this.maintenance()?.costs ?? []).map((c) => c.value)));

  /** Inspection data for the Inspection tab */
  readonly inspection = computed<Asset360Inspection | null>(() => {
    const p = this.page();
    return p ? buildAsset360Inspection(p.asset, p) : null;
  });

  /** Inspection history filter on the Inspection tab */
  readonly inspFilter = signal<'all' | 'Pass' | 'Fail'>('all');
  readonly inspRows = computed(() => {
    const f = this.inspFilter();
    return (this.inspection()?.history ?? []).filter((h) => f === 'all' || h.result === f);
  });

  /** Usage data for the Utilization tab */
  readonly usage = computed<Asset360Utilization | null>(() => {
    const p = this.page();
    return p ? buildAsset360Utilization(p.asset, p) : null;
  });

  /** Hour labels under the usage heatmap (every third hour) */
  readonly hourLabels = Array.from({ length: 24 }, (_, h) => (h % 3 === 0 ? String(h).padStart(2, '0') : ''));

  /** Financial data for the Financial tab */
  readonly finance = computed<Asset360Financial | null>(() => {
    const p = this.page();
    return p ? buildAsset360Financial(p.asset, p) : null;
  });

  /** For percent maths in the template */
  readonly Math = Math;

  /** Warranty and contract data for the Warranty & Contracts tab */
  readonly warrantyTab = computed<Asset360Warranty | null>(() => {
    const p = this.page();
    return p ? buildAsset360Warranty(p.asset, p) : null;
  });

  /** Document data for the Documents tab */
  readonly docsTab = computed<Asset360Documents | null>(() => {
    const p = this.page();
    return p ? buildAsset360Documents(p.asset, p) : null;
  });

  readonly docCat = signal<DocCategory | 'all'>('all');
  readonly docQuery = signal('');
  readonly docId = signal<string | null>(null);

  readonly docRows = computed(() => {
    const cat = this.docCat();
    const q = this.docQuery().trim().toLowerCase();
    return (this.docsTab()?.files ?? []).filter(
      (f) => (cat === 'all' || f.category === cat) && (!q || f.name.toLowerCase().includes(q) || f.tags.some((t) => t.toLowerCase().includes(q)))
    );
  });

  /** Document shown in the details card: the clicked one, else the first in the list */
  readonly selectedDoc = computed<DocFile | null>(() => {
    const rows = this.docRows();
    return rows.find((f) => f.id === this.docId()) ?? rows[0] ?? null;
  });

  /** Compliance data for the Compliance tab */
  readonly complianceTab = computed<Asset360Compliance | null>(() => {
    const p = this.page();
    return p ? buildAsset360Compliance(p.asset, p) : null;
  });

  /** Transfer and custody data for the Movement tab */
  readonly movementTab = computed<Asset360Movement | null>(() => {
    const p = this.page();
    return p ? buildAsset360Movement(p.asset, p) : null;
  });

  /** Audit trail and verification data for the Audit tab */
  readonly auditTab = computed<Asset360Audit | null>(() => {
    const p = this.page();
    return p ? buildAsset360Audit(p.asset, p) : null;
  });

  readonly auditActions: AuditAction[] = ['Created', 'Updated', 'Status Change', 'Transferred', 'Document Added', 'Verified'];
  readonly auditAction = signal<AuditAction | 'all'>('all');
  readonly auditQuery = signal('');

  readonly auditRows = computed(() => {
    const a = this.auditAction();
    const q = this.auditQuery().trim().toLowerCase();
    return (this.auditTab()?.trail ?? []).filter(
      (t) =>
        (a === 'all' || t.action === a) &&
        (!q || [t.field, t.oldValue, t.newValue, t.user].some((v) => v.toLowerCase().includes(q)))
    );
  });

  /** Pill colour for an audit action */
  auditTone(action: AuditAction): string {
    switch (action) {
      case 'Created':
        return 'green';
      case 'Status Change':
        return 'amber';
      case 'Transferred':
        return 'blue';
      case 'Verified':
        return 'purple';
      default:
        return 'grey';
    }
  }

  /** Lifecycle data for the Lifecycle tab */
  readonly lifecycleTab = computed<Asset360Lifecycle | null>(() => {
    const p = this.page();
    return p ? buildAsset360Lifecycle(p.asset, p) : null;
  });

  /** Combined activity feed for the Activity tab */
  readonly activityTab = computed<Asset360Activity | null>(() => {
    const p = this.page();
    return p ? buildAsset360Activity(p.asset, p) : null;
  });

  readonly activityType = signal<ActivityType | 'all'>('all');
  readonly activityQuery = signal('');
  readonly activityLimit = signal(20);

  readonly activityRows = computed(() => {
    const t = this.activityType();
    const q = this.activityQuery().trim().toLowerCase();
    return (this.activityTab()?.items ?? []).filter(
      (i) => (t === 'all' || i.type === t) && (!q || [i.title, i.detail, i.user].some((v) => v.toLowerCase().includes(q)))
    );
  });

  /** Visible feed items grouped by day (Today, Yesterday, then dates) */
  readonly activityDays = computed<ActivityDay[]>(() => {
    const day = 86400000;
    const now = TODAY;
    const today = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();
    const groups: ActivityDay[] = [];
    for (const item of this.activityRows().slice(0, this.activityLimit())) {
      const d = new Date(item.at);
      const start = new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
      const label =
        start === today
          ? 'Today'
          : start === today - day
            ? 'Yesterday'
            : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
      const last = groups[groups.length - 1];
      if (last && last.label === label) last.items.push(item);
      else groups.push({ label, items: [item] });
    }
    return groups;
  });

  activityColor(type: ActivityType): string {
    return ACTIVITY_COLORS[type];
  }

  activityIcon(type: ActivityType): LucideIconData {
    switch (type) {
      case 'Maintenance':
        return Wrench;
      case 'Inspection':
        return ClipboardCheck;
      case 'Movement':
        return Move;
      case 'IoT Alert':
        return TriangleAlert;
      case 'Document':
        return FileText;
      default:
        return History;
    }
  }

  readonly activeTab = signal('overview');
  readonly imageFailed = signal(false);
  readonly menuOpen = signal(false);
  readonly pendingFilter = signal<'all' | 'red' | 'amber' | 'blue'>('all');

  readonly pendingRows = computed(() => {
    const p = this.page();
    const f = this.pendingFilter();
    return p ? p.pending.filter((x) => f === 'all' || x.tone === f) : [];
  });

  @HostListener('document:click')
  closeMenu(): void {
    this.menuOpen.set(false);
  }

  toggleMenu(event: MouseEvent): void {
    event.stopPropagation();
    this.menuOpen.update((v) => !v);
  }

  /** Opens a module page; asset pages get the asset tag. */
  go(link: string | undefined, withTag = false): void {
    const p = this.page();
    if (!link) return;
    void this.router.navigate([link], withTag && p ? { queryParams: { tag: p.tag } } : {});
  }

  openTab(t: TabLink): void {
    if (t.inline) {
      this.activeTab.set(t.key);
      return;
    }
    this.go(t.link, t.withTag);
  }

  /** Value range of the trend chart: the readings plus the threshold, with some head room. */
  private chartRange(m: TelemetryMetric): { lo: number; hi: number } {
    const lo = Math.min(...m.series) * 0.85;
    const hi = Math.max(m.threshold, ...m.series) * 1.08;
    return { lo, hi: hi > lo ? hi : lo + 1 };
  }

  /** Y position (0 at top, 200 at bottom) of a value in the 600 × 200 trend chart. */
  chartY(m: TelemetryMetric, v: number): number {
    const { lo, hi } = this.chartRange(m);
    return 200 - ((v - lo) / (hi - lo)) * 200;
  }

  chartLine(m: TelemetryMetric): string {
    const step = 600 / (m.series.length - 1);
    return m.series.map((v, i) => `${(i * step).toFixed(1)},${this.chartY(m, v).toFixed(1)}`).join(' ');
  }

  chartArea(m: TelemetryMetric): string {
    return `M0,200 L${this.chartLine(m).replace(/ /g, ' L')} L600,200 Z`;
  }

  /** Four axis labels from top to bottom. */
  chartTicks(m: TelemetryMetric): string[] {
    const { lo, hi } = this.chartRange(m);
    const dec = hi - lo < 10 ? 1 : 0;
    return [0, 1, 2, 3].map((i) => (hi - ((hi - lo) * i) / 3).toFixed(dec));
  }

  /** SVG path through the trail points (percent coordinates on a 100 × 100 plan). */
  trailPath(points: { x: number; y: number }[]): string {
    return points.map((pt, i) => `${i ? 'L' : 'M'}${pt.x} ${pt.y}`).join(' ');
  }

  /** Conic gradient for a ring chart: one slice per part (values are percentages of the ring). */
  ring(parts: { value: number; color: string }[]): string {
    let at = 0;
    const stops = parts.map((p) => {
      const from = at;
      at += p.value;
      return `${p.color} ${from}% ${at}%`;
    });
    if (at < 100) stops.push(`#e5e7eb ${at}% 100%`);
    return `conic-gradient(${stops.join(', ')})`;
  }

  /** Single-value ring (health score). */
  scoreRing(value: number, color: string): string {
    return `conic-gradient(${color} 0 ${value}%, #e5e7eb ${value}% 100%)`;
  }

  /** SVG polyline points for a 120 × 28 sparkline. */
  spark(values: number[]): string {
    const step = 120 / (values.length - 1);
    return values.map((v, i) => `${(i * step).toFixed(1)},${(28 - (v / 100) * 26 - 1).toFixed(1)}`).join(' ');
  }

  /** Bars of a fake barcode generated from the tag (decorative). */
  barcodeBars(text: string): { x: number; w: number }[] {
    const bars: { x: number; w: number }[] = [];
    let x = 0;
    for (const ch of text + text) {
      const c = ch.charCodeAt(0);
      const w = (c % 3) + 1;
      bars.push({ x, w });
      x += w + ((c >> 2) % 2) + 1;
    }
    return bars;
  }

  barcodeWidth(text: string): number {
    const bars = this.barcodeBars(text);
    const last = bars[bars.length - 1];
    return last ? last.x + last.w : 1;
  }

  /** Two-letter initials for a person's avatar */
  initials(name: string): string {
    return name
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((w) => w[0].toUpperCase())
      .join('');
  }

  print(): void {
    this.menuOpen.set(false);
    window.print();
  }
}
