import { useRef, useState } from 'react';

export default function LoginPage({ useCases, onLoggedIn }) {
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  const submitting = useRef(false);

  const handleSubmit = async (event) => {
    event.preventDefault();
    if (submitting.current) return;
    submitting.current = true;
    setError('');
    setLoading(true);
    try {
      onLoggedIn(await useCases.login(username, password));
    } catch (e) {
      setError(e?.code === 'auth.credentials_required' ? 'Ingrese usuario y contraseña.'
        : e?.status === 401 ? 'Usuario o contraseña incorrectos.'
          : 'No se pudo iniciar sesión. Revise la conexión e intente nuevamente.');
    } finally {
      submitting.current = false;
      setLoading(false);
    }
  };

  return (
    <main className="login">
      <form className="card login__form" onSubmit={handleSubmit}>
        <h1>POS Odoo</h1>
        <p className="muted">Inicie sesión como operador</p>

        <label>
          Usuario
          <input value={username} onChange={(e) => setUsername(e.target.value)} autoComplete="username" autoFocus disabled={loading} />
        </label>
        <label>
          Contraseña
          <input type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" disabled={loading} />
        </label>

        {error && <p className="error" role="alert">{error}</p>}

        {loading && <p role="status">Ingresando…</p>}
        <button type="submit" disabled={loading}>Ingresar</button>
      </form>
    </main>
  );
}
