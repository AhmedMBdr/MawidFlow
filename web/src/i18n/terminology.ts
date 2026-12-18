import type { components } from '../api/schema';
import type { SupportedLocale } from './index';

export type TerminologyPreset = components['schemas']['TerminologyPreset'];

export interface TerminologyLabels {
  provider: string;
  providers: string;
  customer: string;
  customers: string;
}

const TERMINOLOGY_MAP: Record<TerminologyPreset, Record<SupportedLocale, TerminologyLabels>> = {
  DoctorPatient: {
    en: {
      provider: 'Doctor',
      providers: 'Doctors',
      customer: 'Patient',
      customers: 'Patients',
    },
    ar: {
      provider: 'طبيب',
      providers: 'أطباء',
      customer: 'مريض',
      customers: 'مرضى',
    },
  },
  SpecialistClient: {
    en: {
      provider: 'Specialist',
      providers: 'Specialists',
      customer: 'Client',
      customers: 'Clients',
    },
    ar: {
      provider: 'أخصائي',
      providers: 'أخصائيون',
      customer: 'عميل',
      customers: 'عملاء',
    },
  },
  ConsultantGuest: {
    en: {
      provider: 'Consultant',
      providers: 'Consultants',
      customer: 'Guest',
      customers: 'Guests',
    },
    ar: {
      provider: 'مستشار',
      providers: 'مستشارون',
      customer: 'ضيف',
      customers: 'ضيوف',
    },
  },
};

export function getTerminology(
  preset: TerminologyPreset,
  locale: SupportedLocale,
): TerminologyLabels {
  return TERMINOLOGY_MAP[preset][locale];
}
