// Fill these in before going public. They appear on the Privacy, Terms and Cookies pages.
export const SITE = {
  name: "PlayHub",
  operator: "[Operator name / company]",
  contactEmail: "[privacy@your-domain.example]",
  country: "[Country of the operator]",
  lastUpdated: "2026-12-04",
  /** The maker's portfolio and its contact page (set VITE_PORTFOLIO_URL at build time to change it). */
  portfolioUrl: ((import.meta.env.VITE_PORTFOLIO_URL as string | undefined) || "https://tal-frumkin.up.railway.app").replace(/\/$/, ""),
  githubUrl: "https://github.com/Falupi22",
};

export const PORTFOLIO_CONTACT_URL = `${SITE.portfolioUrl}/en/contact/`;
