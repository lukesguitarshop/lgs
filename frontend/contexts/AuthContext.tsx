'use client';

import React, { createContext, useContext, useState, useEffect, useCallback } from 'react';
import {
  User,
  ImpersonationInfo,
  getStoredUser,
  getToken,
  login as authLogin,
  register as authRegister,
  logout as authLogout,
  getCurrentUser,
  isAuthenticated as checkIsAuthenticated,
  getImpersonation,
  isImpersonationExpired,
  endImpersonation as authEndImpersonation,
  removeToken,
  removeStoredUser,
  isSessionEndedError,
  renewSessionIfDue,
} from '@/lib/auth';
import { clearCart } from '@/lib/cart';
import { trackLogin, trackSignUp } from '@/lib/analytics';
import { clearAdminCache } from '@/lib/admin-cache';
import { linkVisitorToAccount } from '@/lib/visit-source';

interface AuthContextType {
  user: User | null;
  isAuthenticated: boolean;
  isGuest: boolean;
  isAdmin: boolean;
  /** Guest seller: has the seller portal. Independent of isAdmin. */
  isSeller: boolean;
  isLoading: boolean;
  impersonation: ImpersonationInfo | null;
  endImpersonation: () => void;
  login: (email: string, password: string) => Promise<void>;
  register: (email: string, password: string, fullName: string) => Promise<void>;
  logout: () => void;
  refreshUser: () => Promise<void>;
  showLoginModal: boolean;
  setShowLoginModal: (show: boolean) => void;
  showRegisterModal: boolean;
  setShowRegisterModal: (show: boolean) => void;
  onRegisterSuccess: (() => void) | null;
  setOnRegisterSuccess: (callback: (() => void) | null) => void;
}

const AuthContext = createContext<AuthContextType | undefined>(undefined);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [user, setUser] = useState<User | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [showLoginModal, setShowLoginModal] = useState(false);
  const [showRegisterModal, setShowRegisterModal] = useState(false);
  const [onRegisterSuccess, setOnRegisterSuccess] = useState<(() => void) | null>(null);
  const [impersonation, setImpersonation] = useState<ImpersonationInfo | null>(null);

  const isAuthenticated = !!user && !user.isGuest;
  const isGuest = !!user && user.isGuest;
  const isAdmin = !!user && !user.isGuest && user.isAdmin;
  const isSeller = !!user && !user.isGuest && !!user.isSeller;

  // Initialize auth state from localStorage
  useEffect(() => {
    const initAuth = async () => {
      setImpersonation(getImpersonation());
      const token = getToken();
      if (token) {
        // Try to get user from localStorage first
        const storedUser = getStoredUser();
        if (storedUser) {
          setUser(storedUser);
          // The stored user is who the API said this token was last time, so pages can
          // start on it right away. Waiting for the check below first put a full network
          // round trip in front of every page's own requests. If the token turns out to
          // be dead, the catch signs the visitor out; the API rejects anything a stale
          // session tried in the meantime.
          setIsLoading(false);
        }

        // Then validate with API
        try {
          const currentUser = await getCurrentUser();
          setUser(currentUser);
          // Still signed in: top the token back up to its full lifetime (at most daily).
          void renewSessionIfDue();
        } catch (error) {
          if (getImpersonation()) {
            // Don't tear down an impersonated session just because this call failed.
            // The handoff page navigates away immediately after storing the token,
            // which aborts this very request - that is not an expired token. Only the
            // token's own expiry is trusted; until then keep the stored session.
            if (isImpersonationExpired()) {
              removeToken();
              removeStoredUser();
              setUser(null);
            }
          } else if (isSessionEndedError(error)) {
            // The API itself said the token is no good (expired, or the account is gone).
            authLogout();
            clearAdminCache();
            setUser(null);
          } else if (!getStoredUser()) {
            // Couldn't reach the API and there is no stored user to show. Keep the token
            // for the next load rather than throwing a good sign-in away.
            setUser(null);
          }
          // Otherwise the check simply didn't get an answer (offline, flaky signal, API
          // restarting). That says nothing about the token, so the session stays.
        }
      }
      setIsLoading(false);
    };

    initAuth();
  }, []);

  // Whoever is signed in here owns this browser's earlier arrivals (?from=tiktok), so
  // their orders can be traced to them. Not for admins, and not while an admin is
  // signed in as a customer: that browser's history is the admin's.
  useEffect(() => {
    if (user && !user.isGuest && !user.isAdmin && !impersonation) {
      linkVisitorToAccount(user.id);
    }
  }, [user, impersonation]);

  const login = useCallback(async (email: string, password: string) => {
    const response = await authLogin(email, password);
    setUser(response.user);
    setShowLoginModal(false);
    trackLogin('email');
  }, []);

  const register = useCallback(async (email: string, password: string, fullName: string) => {
    const response = await authRegister(email, password, fullName);
    // With email verification, registration no longer returns a user/token
    // The RegisterModal handles showing the verification message
    if (response.user) {
      setUser(response.user);
      setShowRegisterModal(false);
      trackSignUp('email');
      // Call the success callback if set, then clear it
      if (onRegisterSuccess) {
        onRegisterSuccess();
        setOnRegisterSuccess(null);
      }
    }
    // If only message returned, the RegisterModal will show the verification message
  }, [onRegisterSuccess]);

  const endImpersonation = useCallback(() => {
    authEndImpersonation();
    setImpersonation(null);
    setUser(null);
    // The tab was opened by the admin page, so it can close itself. If the browser
    // refuses (tab was reloaded or opened manually), fall back to the admin portal.
    window.close();
    window.location.href = '/admin';
  }, []);

  const logout = useCallback(() => {
    // Logging out of an impersonated tab ends the impersonation, not the admin's session,
    // and leaves the admin's cart (which lives in shared localStorage) alone.
    if (getImpersonation()) {
      endImpersonation();
      return;
    }
    authLogout();
    clearCart();
    clearAdminCache();
    setUser(null);
  }, [endImpersonation]);

  const refreshUser = useCallback(async () => {
    if (checkIsAuthenticated()) {
      try {
        const currentUser = await getCurrentUser();
        setUser(currentUser);
      } catch (error) {
        // Same reasoning as initAuth: a failed refresh is not proof the
        // impersonation token is dead, so don't drop the session over it.
        if (getImpersonation() && !isImpersonationExpired()) return;
        // And outside impersonation, only the API rejecting the token ends the session.
        if (!getImpersonation() && !isSessionEndedError(error)) return;
        authLogout();
        setUser(null);
      }
    }
  }, []);

  const value: AuthContextType = {
    user,
    isAuthenticated,
    isGuest,
    isAdmin,
    isSeller,
    isLoading,
    impersonation,
    endImpersonation,
    login,
    register,
    logout,
    refreshUser,
    showLoginModal,
    setShowLoginModal,
    showRegisterModal,
    setShowRegisterModal,
    onRegisterSuccess,
    setOnRegisterSuccess,
  };

  return (
    <AuthContext.Provider value={value}>
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth() {
  const context = useContext(AuthContext);
  if (context === undefined) {
    throw new Error('useAuth must be used within an AuthProvider');
  }
  return context;
}
