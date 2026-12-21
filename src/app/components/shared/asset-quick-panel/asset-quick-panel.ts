import { Component, ElementRef, HostListener, ViewChild, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { ASSET_RECORDS, AssetRecord } from 'shared-ui';

/**
 * Tab fixed in the bottom-right corner of the screen. Clicking it expands a panel from the right edge that lists the
 * assets of the Asset List (Asset Name, Asset Tag / ID) with a search box; clicking the tab again (or Esc) collapses it.
 * Clicking an asset opens its full Asset 360° View page (/asset-360/<tag>) and closes the panel.
 */
@Component({
  selector: 'app-asset-quick-panel',
  standalone: true,
  templateUrl: './asset-quick-panel.html',
  styleUrls: ['./asset-quick-panel.css']
})
export class AssetQuickPanel {
  @ViewChild('searchBox') private searchBox?: ElementRef<HTMLInputElement>;

  private readonly router = inject(Router);

  readonly open = signal(false);
  readonly query = signal('');
  /** Snapshot of the Asset List, refreshed each time the panel opens (assets can be added or removed meanwhile). */
  private readonly assets = signal<AssetRecord[]>([]);

  readonly total = computed(() => this.assets().length);
  readonly rows = computed(() => {
    const q = this.query().trim().toLowerCase();
    const all = this.assets();
    return q ? all.filter((a) => a.name.toLowerCase().includes(q) || a.tag.toLowerCase().includes(q)) : all;
  });

  toggle(): void {
    if (this.open()) {
      this.close();
      return;
    }
    this.assets.set([...ASSET_RECORDS]);
    this.open.set(true);
    setTimeout(() => this.searchBox?.nativeElement.focus(), 250);
  }

  close(): void {
    this.open.set(false);
  }

  /** Opens the asset's full Asset 360° View page and closes the panel. */
  showAsset(asset: AssetRecord): void {
    this.close();
    void this.router.navigate(['/asset-360', asset.tag]);
  }

  onSearch(value: string): void {
    this.query.set(value);
  }

  clearSearch(): void {
    this.query.set('');
    this.searchBox?.nativeElement.focus();
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.open()) this.close();
  }
}
