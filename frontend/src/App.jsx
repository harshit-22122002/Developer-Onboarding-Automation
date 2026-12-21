import { Route, Routes } from 'react-router-dom'
import { RedirectIfAuthenticated, RequireAuth } from './auth'
import AdminDashboard from './pages/AdminDashboard'
import DeveloperDashboard from './pages/DeveloperDashboard'
import LoginPage from './pages/LoginPage'
import RegisterPage from './pages/RegisterPage'
import './App.css'

export default function App() {
  return (
    <Routes>
      <Route
        path="/"
        element={(
          <RedirectIfAuthenticated>
            <LoginPage />
          </RedirectIfAuthenticated>
        )}
      />
      <Route
        path="/register"
        element={(
          <RedirectIfAuthenticated>
            <RegisterPage />
          </RedirectIfAuthenticated>
        )}
      />
      <Route
        path="/admin"
        element={(
          <RequireAuth role="Admin">
            <AdminDashboard />
          </RequireAuth>
        )}
      />
      <Route
        path="/developer"
        element={(
          <RequireAuth role="Developer">
            <DeveloperDashboard />
          </RequireAuth>
        )}
      />
    </Routes>
  )
}
