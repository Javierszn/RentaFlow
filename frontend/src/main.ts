import { provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';
import { Component } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { RouterOutlet, provideRouter, withInMemoryScrolling } from '@angular/router';
import { routes } from './app/app.routes';
import { authInterceptor } from './app/core/auth.interceptor';
import { errorInterceptor } from './app/core/error.interceptor';
import { ToastOutlet } from './app/shared/toast-outlet';

@Component({
  selector: 'rf-root', imports: [RouterOutlet, ToastOutlet],
  template: '<router-outlet />@defer (on immediate) { <rf-toasts /> }',
})
class App {}

void bootstrapApplication(App, { providers: [
  provideRouter(routes, withInMemoryScrolling({ scrollPositionRestoration: 'top' })),
  provideHttpClient(withXhr(), withInterceptors([errorInterceptor, authInterceptor])),
] }).catch(error => console.error(error));

