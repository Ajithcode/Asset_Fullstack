import { ApplicationConfig, LOCALE_ID } from '@angular/core';
import { appLocale } from './i18n/locale';
import { provideRouter, TitleStrategy } from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { routes } from './app.routes';
import { authInterceptor } from './auth-interceptor';
import { FixedTitleStrategy } from './fixed-title.strategy';
import { ProcessAutomationService } from './components/pages/process-automation/services/process-automation.service';
export const appConfig: ApplicationConfig = {
  providers: [
    ProcessAutomationService,
    { provide: LOCALE_ID, useFactory: appLocale },
    provideRouter(routes),
    { provide: TitleStrategy, useClass: FixedTitleStrategy },
    provideHttpClient(withInterceptors([authInterceptor]))
  ]
};