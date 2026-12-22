import { AfterViewInit, Component, DestroyRef, ElementRef, HostBinding, NgZone, ViewChild, inject } from '@angular/core';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { filter } from 'rxjs';
import { Topbar } from '../topbar/topbar';
import { Sidebar } from '../sidebar/sidebar';
import { ScrollReveal } from './scroll-reveal';
import { FormReveal } from './form-reveal';
import { OverflowGuard } from './overflow-guard';
import { AssetQuickPanel } from '../asset-quick-panel/asset-quick-panel';

@Component({
  standalone: true,
  selector: 'app-layout',
  imports: [CommonModule, RouterOutlet, Topbar, Sidebar, AssetQuickPanel],
  templateUrl: './layout.html',
  styleUrls: ['./layout.css']
})
export class Layout implements AfterViewInit {
  /** Below this width the sidebar starts as an icon rail (the user can still expand it with the toggle). */
  static readonly NARROW_QUERY = '(max-width: 1365.98px)';
  collapsed = typeof window !== 'undefined' && !!window.matchMedia && window.matchMedia(Layout.NARROW_QUERY).matches;

  @ViewChild('content', { static: true }) private content!: ElementRef<HTMLElement>;
  private readonly zone = inject(NgZone);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  private reveal?: ScrollReveal;
  private formReveal?: FormReveal;
  private overflowGuard?: OverflowGuard;

  @HostBinding('class.sidebar-collapsed') get isSidebarCollapsed() { return this.collapsed; }

  ngAfterViewInit(): void {
    if (typeof window === 'undefined') return;
    // Crossing the 1366 px breakpoint (resize, browser zoom, Windows scaling) collapses / expands the sidebar again
    const narrow = window.matchMedia(Layout.NARROW_QUERY);
    const onNarrow = (e: MediaQueryListEvent) => this.zone.run(() => (this.collapsed = e.matches));
    narrow.addEventListener('change', onNarrow);
    this.destroyRef.onDestroy(() => narrow.removeEventListener('change', onNarrow));
    // observers run outside Angular so they never trigger change detection
    this.zone.runOutsideAngular(() => {
      this.reveal = new ScrollReveal(this.content.nativeElement);
      this.reveal.start();
      this.formReveal = new FormReveal();
      this.formReveal.start();
      this.overflowGuard = new OverflowGuard(this.content.nativeElement);
      this.overflowGuard.start();
    });
    this.router.events
      .pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.reveal?.pageOpened());
    this.destroyRef.onDestroy(() => { this.reveal?.stop(); this.formReveal?.stop(); this.overflowGuard?.stop(); });
  }

  onCollapseChange(value: boolean): void {
    this.collapsed = value;
  }

  onToggleSidebar(): void {
    this.collapsed = !this.collapsed;
  }
}
