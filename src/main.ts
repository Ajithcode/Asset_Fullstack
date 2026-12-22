import { initFederation } from '@angular-architects/native-federation';
import { loadRuntime, showConfigError } from './app/runtime-config/runtime-config';

// /config.json (per-site, not part of the build) must be loaded first: environment.ts and the module map read it when
// the shell and the remotes are first evaluated.
loadRuntime()
  .then(() =>
    initFederation('federation.manifest.json')
      .catch(err => console.error(err))
      .then(_ => import('./bootstrap'))
      .catch(err => console.error(err))
  )
  .catch(showConfigError);
