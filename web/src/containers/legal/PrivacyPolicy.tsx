import { useTranslation } from "react-i18next";
import LegalDocumentPage, { LegalSection } from "./LegalDocumentPage";

export default function PrivacyPolicy() {
  const { t } = useTranslation();

  const sections: LegalSection[] = [
    {
      title: t("legal.privacy.controllerTitle"),
      body: t("legal.privacy.controllerBody"),
    },
    {
      title: t("legal.privacy.dataCollectedTitle"),
      body: t("legal.privacy.dataCollectedBody"),
    },
    {
      title: t("legal.privacy.purposeTitle"),
      body: t("legal.privacy.purposeBody"),
    },
    {
      title: t("legal.privacy.sharingTitle"),
      body: t("legal.privacy.sharingBody"),
    },
    {
      title: t("legal.privacy.rightsTitle"),
      body: t("legal.privacy.rightsBody"),
    },
    {
      title: t("legal.privacy.retentionTitle"),
      body: t("legal.privacy.retentionBody"),
    },
  ];

  return (
    <LegalDocumentPage
      title={t("legal.privacyTitle")}
      lastUpdated={t("legal.lastUpdated")}
      intro={t("legal.privacyIntro")}
      sections={sections}
      relatedLink={{ to: "/terms", label: t("legal.termsLink") }}
    />
  );
}
