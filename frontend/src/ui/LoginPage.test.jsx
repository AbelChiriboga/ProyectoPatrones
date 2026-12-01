import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import LoginPage, { describeLoginError } from './LoginPage.jsx';
import { ApiError } from '../infrastructure/httpPosApi.js';

describe('LoginPage lockout messages', () => {
  it('shows the remaining attempts sent by the API', () => {
    const error = new ApiError(401, 'auth.invalid_credentials', 'Usuario o contraseña incorrectos. Le quedan 2 intentos antes de que la cuenta se bloquee.', { remainingAttempts: 2 });

    expect(describeLoginError(error)).toEqual({
      tone: 'notice-error',
      title: null,
      message: 'Usuario o contraseña incorrectos. Le quedan 2 intentos antes de que la cuenta se bloquee.',
    });
  });

  it('warns more strongly on the last attempt', () => {
    const error = new ApiError(401, 'auth.invalid_credentials', 'Le queda 1 intento', { remainingAttempts: 1 });
    expect(describeLoginError(error).tone).toBe('notice-warning');
  });

  it('shows a locked-account notice for HTTP 423', () => {
    const error = new ApiError(423, 'auth.locked', 'Cuenta bloqueada por 3 intentos fallidos. Solicite a un administrador que la desbloquee.', { locked: true });

    expect(describeLoginError(error)).toEqual({
      tone: 'notice-rejected',
      title: 'Cuenta bloqueada',
      message: 'Cuenta bloqueada por 3 intentos fallidos. Solicite a un administrador que la desbloquee.',
    });
  });

  it('keeps the plain message for other errors', () => {
    expect(describeLoginError(new Error('No se pudo conectar'))).toEqual({ tone: 'notice-error', title: null, message: 'No se pudo conectar' });
  });

  it('renders the login form without an error initially', () => {
    const html = renderToStaticMarkup(<LoginPage useCases={{ login: async () => 'x' }} onLoggedIn={() => {}} />);
    expect(html).toContain('Iniciar Sesión');
    expect(html).not.toContain('login-error');
  });
});
