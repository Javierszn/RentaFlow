import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, mergeMap, throwError } from 'rxjs';
import { ProblemDetails } from './api.models';
import { ToastService } from '../shared/toast';

export const SILENT_ERROR = new HttpContextToken(() => false);

export async function errorMessage(error: unknown): Promise<{ message: string; reference?: string }> {
  if (!(error instanceof HttpErrorResponse)) return { message: 'Ocurrió un error inesperado.' };
  let body: unknown = error.error;
  if (body instanceof Blob) {
    try { body = JSON.parse(await body.text()) as unknown; } catch { body = null; }
  }
  const problem = body && typeof body === 'object' ? body as ProblemDetails : undefined;
  const fallbacks: Record<number, string> = {
    0: 'No hay conexión con el servidor. Intenta de nuevo.',
    400: 'Revisa los datos e inténtalo de nuevo.',
    401: 'Las credenciales son incorrectas o la sesión venció.',
    403: 'Tu perfil no tiene permiso para realizar esta acción.',
    404: 'El recurso solicitado ya no está disponible.',
    409: 'La operación entra en conflicto con el estado actual. Actualiza e inténtalo de nuevo.',
    413: 'El archivo supera el tamaño permitido.',
    429: 'Se alcanzó el límite de solicitudes. Espera un momento.',
  };
  const invalidFields = Object.keys(problem?.errors ?? {});
  const message = invalidFields.length > 0
    ? 'Revisa los campos del formulario e inténtalo de nuevo.'
    : problem?.detail || fallbacks[error.status] || 'El servidor no pudo completar la operación.';
  return { message, reference: problem?.correlationId || error.headers.get('X-Correlation-Id') || undefined };
}

export const errorInterceptor: HttpInterceptorFn = (request, next) => {
  if (request.context.get(SILENT_ERROR)) return next(request);
  const toast = inject(ToastService);
  return next(request).pipe(catchError((error: unknown) => from(errorMessage(error)).pipe(
    mergeMap(({ message, reference }) => {
      toast.show(message, 'error', reference);
      return throwError(() => error);
    }),
  )));
};

