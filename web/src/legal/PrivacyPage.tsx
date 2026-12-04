import { Link } from "react-router";
import { LegalPage } from "./LegalPage";
import { SITE } from "./site";

export function PrivacyPage() {
  return (
    <LegalPage title="Privacy Policy">
      <p>
        This policy explains what {SITE.name} (operated by {SITE.operator}, {SITE.country}) collects when you use the site, why, and what
        choices you have. Questions: <a href={`mailto:${SITE.contactEmail}`}>{SITE.contactEmail}</a>.
      </p>

      <h2>What we collect</h2>
      <ul>
        <li>
          <b>Account data from your sign-in provider</b> (Google, Microsoft or GitHub): a provider user ID, your name, email address and
          profile picture URL. We never receive your password.
        </li>
        <li>
          <b>Game data</b>: games you played, when, your placement, result and score, and the rooms they took place in.
        </li>
        <li>
          <b>Technical data</b>: server logs with IP address, browser type and errors, used for security and troubleshooting.
        </li>
        <li>
          <b>Chat messages</b> are relayed to the players in your room and kept in server memory only while the room is open (at most the
          last 100 messages). They are not written to our database.
        </li>
        <li>
          <b>Friends and parties</b>: who you are friends with (and pending requests), the parties you belong to, and the private messages
          and party messages you send. Other players can find you by your @username, your display name, or your exact email address. Search
          never shows anyone's email.
        </li>
        <li>
          <b>Contact form</b>: the name, email, subject and message you send, so the operator can reply.
        </li>
        <li>
          <b>AI features.</b> Some text is sent to an AI model: Bingo themes you type (to generate words), the Backgammon position when you
          ask the coach for a hint, chat messages in which you mention a bot by name (so it can reply), and the questions, guesses and story
          lines you write in 20 Questions and Story Duel. Your name and account details are
          not sent, except the display name of a player a bot replies to. The model is either run on our own server or provided by Anthropic.
        </li>
        <li>
          <b>AI log.</b> Each AI request and answer is recorded with your account (to look into problems, measure quality and cost, and
          improve the prompts and models), together with any 👍/👎 ratings you give. Generated Bingo word lists are saved and reused for
          other rooms.
        </li>
      </ul>

      <h2>Why we use it</h2>
      <ul>
        <li>To sign you in and keep you signed in (necessary to provide the service).</li>
        <li>To run games, show leaderboards, game history and your personal statistics.</li>
        <li>To keep the community safe: moderation, banning abusive accounts, preventing abuse and fixing errors.</li>
      </ul>
      <p>We do not sell your data, show ads, or use third-party analytics or tracking.</p>

      <h2>Who else processes it</h2>
      <ul>
        <li>Your chosen sign-in provider (Google, Microsoft or GitHub), under their own privacy policies.</li>
        <li>Our hosting provider, which stores the database and server logs.</li>
        <li>Anthropic, for the AI features above when the site uses Claude as its AI model.</li>
      </ul>

      <h2>How long we keep it</h2>
      <ul>
        <li>Account data: until you delete your account.</li>
        <li>Game history: up to 2 years, then deleted automatically.</li>
        <li>Private and party messages: up to 1 year. Friendships and parties: until you remove them or delete your account.</li>
        <li>Contact messages: up to 1 year.</li>
        <li>Moderation audit log: up to 1 year.</li>
        <li>AI log and ratings: up to 90 days, and removed when you delete your account.</li>
        <li>Server logs: up to 14 days. Database backups: up to 30 days.</li>
      </ul>

      <h2>Your choices and rights</h2>
      <ul>
        <li>
          <b>Access & portability</b>: download all your data from <Link to="/account">Account &amp; privacy</Link>.
        </li>
        <li>
          <b>Correction</b>: change your display name at any time.
        </li>
        <li>
          <b>Deletion</b>: delete your account from <Link to="/account">Account &amp; privacy</Link>. Your personal data is erased
          immediately; your past results remain in other players' history as “Deleted player”. Backups containing your data expire within
          30 days.
        </li>
        <li>
          Depending on where you live, you may have further rights (for example to object or to complain to a data protection authority).
          Contact us to exercise them.
        </li>
      </ul>

      <h2>Children</h2>
      <p>{SITE.name} is not directed at children under 13, and we do not knowingly collect their data.</p>

      <h2>Changes</h2>
      <p>We will update this page and its date when this policy changes. Significant changes will be announced on the site.</p>
    </LegalPage>
  );
}
