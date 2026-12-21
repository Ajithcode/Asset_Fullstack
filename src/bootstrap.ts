import 'zone.js';
import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';
import { installLocale } from './app/i18n/locale';

// Non-English language: locale data + toLocale*/Intl defaults must be in place before the first component renders
installLocale()
  .then(() => bootstrapApplication(App, appConfig))
  .catch((err) => console.error(err));
