import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

export default function App() {
  const { t, i18n } = useTranslation();
  const isRtl = i18n.language === 'ar';

  useEffect(() => {
    document.documentElement.lang = i18n.language;
    document.documentElement.dir = isRtl ? 'rtl' : 'ltr';
  }, [i18n.language, isRtl]);

  const toggleLanguage = () => {
    void i18n.changeLanguage(isRtl ? 'en' : 'ar');
  };

  return (
    <main className="min-h-screen bg-white text-ink flex items-center justify-center p-6">
      <section className="w-full max-w-md rounded-xl border border-neutral-200 p-6 text-start">
        <div className="flex items-center justify-between gap-4">
          <h1 className="text-2xl font-semibold text-ink">{t('brand')}</h1>
          <button
            type="button"
            onClick={toggleLanguage}
            className="min-h-[44px] min-w-[44px] rounded-lg bg-primary px-4 text-sm font-medium text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2"
          >
            {t('switchLang')}
          </button>
        </div>
        <p className="mt-3 text-sm text-neutral-600">{t('subtitle')}</p>
      </section>
    </main>
  );
}
