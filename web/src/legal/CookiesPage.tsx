import { LegalPage } from "./LegalPage";
import { SITE } from "./site";

export function CookiesPage() {
  return (
    <LegalPage title="Cookie Notice">
      <p>{SITE.name} uses only cookies and storage that are strictly necessary for the site to work. We use no advertising or analytics cookies.</p>
      <table>
        <thead>
          <tr>
            <th>Name</th>
            <th>Purpose</th>
            <th>Duration</th>
          </tr>
        </thead>
        <tbody>
          <tr>
            <td>playhub.auth</td>
            <td>Keeps you signed in (encrypted, HTTP-only).</td>
            <td>30 days, renewed while you use the site</td>
          </tr>
          <tr>
            <td>playhub.external</td>
            <td>Temporary, only during sign-in with Google, Microsoft or GitHub.</td>
            <td>10 minutes</td>
          </tr>
          <tr>
            <td>.AspNetCore.Correlation.*, .AspNetCore.OAuth.*</td>
            <td>Protects the sign-in redirect against forgery.</td>
            <td>Minutes, during sign-in</td>
          </tr>
          <tr>
            <td>mantine-color-scheme-value (local storage)</td>
            <td>Remembers light or dark mode.</td>
            <td>Until you clear it</td>
          </tr>
        </tbody>
      </table>
      <p>Because these are strictly necessary, there is no consent banner. Blocking them will prevent you from signing in.</p>
    </LegalPage>
  );
}
