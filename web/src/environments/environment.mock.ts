import { Environment } from './environment.model';

// Used only through fileReplacements in the `mock` build configuration (angular.json),
// never in a production build.
export const environment: Environment = {
  apiBaseUrl: 'http://localhost:4010',
  auth: null,
};
