import { Component, NgZone, PLATFORM_ID, inject, signal } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { RouterOutlet } from '@angular/router';
import { I18n } from './i18n/i18n';
import { AuthService, ToastHost, installMenuViewportGuard } from 'shared-ui';
import { ThemeService } from './components/services/theme.service';

@Component({
  standalone: true,
  selector: 'app-root',
  imports: [RouterOutlet, ToastHost],
  templateUrl: './app.html',
  styleUrls: ['./app.css']
})
export class App {
  protected readonly title = signal('frontend');

  constructor() {
    // Language chosen in the user menu (English by default); translates the shell and every federated remote.
    inject(I18n).start();
    // Light / dark theme from the first screen (sign-in too), following the browser theme
    inject(ThemeService);
    // One guard for every module: action menus (⋮) stay inside the visible screen.
    // Outside the Angular zone: its observer/listeners/frames must not trigger app-wide change detection.
    if (isPlatformBrowser(inject(PLATFORM_ID))) {
      inject(NgZone).runOutsideAngular(() => installMenuViewportGuard());
      // Signed in from an earlier visit: refresh the stored account (GET api/auth/me) in case an administrator changed it
      inject(AuthService).refreshProfile();
    }
  }
}
