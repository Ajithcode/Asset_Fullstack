import { Injectable, inject } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';

/** Keeps the browser tab title fixed to "Asset360", ignoring route titles */
@Injectable()
export class FixedTitleStrategy extends TitleStrategy {
  private readonly title = inject(Title);

  override updateTitle(_snapshot: RouterStateSnapshot): void {
    this.title.setTitle('Asset360');
  }
}
