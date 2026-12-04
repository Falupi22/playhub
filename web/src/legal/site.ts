// Who runs the site. Shown on the Privacy, Terms, Cookies and Accessibility pages.
export const SITE = {
  name: "PlayHub",
  operator: "Tal Frumkin",
  contactEmail: "talfru22@gmail.com",
  country: "Israel",
  /** The youngest age allowed to use the site (players chat with strangers). */
  minimumAge: 16,
  lastUpdated: "2026-12-05",
  /** The maker's portfolio and its contact page (set VITE_PORTFOLIO_URL at build time to change it). */
  portfolioUrl: ((import.meta.env.VITE_PORTFOLIO_URL as string | undefined) || "https://tal-frumkin.up.railway.app").replace(/\/$/, ""),
  githubUrl: "https://github.com/Falupi22",
};

export const PORTFOLIO_CONTACT_URL = `${SITE.portfolioUrl}/en/contact/`;
