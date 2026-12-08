import { useTranslation } from "react-i18next";
import LegalDocumentPage, { LegalSection } from "./LegalDocumentPage";

export default function TermsOfUse() {
  const { t } = useTranslation();

  const sections: LegalSection[] = [
    {
      title: t("legal.terms.platformRoleTitle"),
      body: t("legal.terms.platformRoleBody"),
    },
    {
      title: t("legal.terms.accountsTitle"),
      body: t("legal.terms.accountsBody"),
    },
    {
      title: t("legal.terms.conductTitle"),
      body: t("legal.terms.conductBody"),
    },
    {
      title: t("legal.terms.listingsTitle"),
      body: t("legal.terms.listingsBody"),
    },
    {
      title: t("legal.terms.liabilityTitle"),
      body: t("legal.terms.liabilityBody"),
    },
    {
      title: t("legal.terms.contactTitle"),
      body: t("legal.terms.contactBody"),
    },
  ];

  return (
    <LegalDocumentPage
      title={t("legal.termsTitle")}
      lastUpdated={t("legal.lastUpdated")}
      intro={t("legal.termsIntro")}
      sections={sections}
      relatedLink={{ to: "/privacy", label: t("legal.privacyLink") }}
    />
  );
}
