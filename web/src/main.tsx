import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import App from './App.tsx';
import './index.css';

void i18n.use(initReactI18next).init({
  resources: {
    ar: {
      translation: {
        brand: 'موعد فلو',
        subtitle: 'بوابة حجز المواعيد وإدارة الاستقبال',
        switchLang: 'English',
      },
    },
    en: {
      translation: {
        brand: 'MawidFlow',
        subtitle: 'Appointment booking & front-desk portal',
        switchLang: 'العربية',
      },
    },
  },
  lng: 'ar',
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
});

const queryClient = new QueryClient();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <App />
    </QueryClientProvider>
  </StrictMode>,
);
