import { Environment } from './environment.model';

export const environment: Environment = {
  apiBaseUrl: 'http://localhost:5080',
  auth: {
    authority: 'http://localhost:8080/realms/apm',
    clientId: 'apm-web',
  },
};
