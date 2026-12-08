import React from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import AuthPage from './AuthPage'
import Home from './Home'
import ProjectPage from './ProjectPage'
import { getToken } from './api'

export function Protected({ children }: { children: React.ReactNode }) {
  return getToken() ? <>{children}</> : <Navigate to="/auth" replace />
}

export default function AppRoutes() {
  return (
    <Routes>
      <Route path="/auth" element={<AuthPage />} />
      <Route path="/" element={<Protected><Home /></Protected>} />
      <Route path="/projects/:id" element={<Protected><ProjectPage /></Protected>} />
    </Routes>
  )
}
