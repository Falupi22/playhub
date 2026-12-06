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
          profile picture URL. We never receive your password for those services.
        </li>
        <li>
          <b>If you sign up with a username and password</b>: your @username, display name and a salted, one-way hash of your
          password. We never store the password itself and can't read it. There's no email on these accounts, so a forgotten password
          can't be reset.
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
          <b>Moderation</b>: bans and other admin actions, with the reason, so decisions can be reviewed.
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
        <li>To answer your messages.</li>
        <li>To check and improve the AI features (quality, cost and safety), using the AI log described above.</li>
      </ul>
      <p>
        We use your data to provide the service you sign up for, and for our legitimate interest in keeping it safe and working well. You can
        stop at any time by deleting your account.
      </p>
      <p>We do not sell your data, show ads, or use third-party analytics or tracking.</p>

      <h2>Who else processes it</h2>
      <p>These services handle data for us, only for the purposes above:</p>
      <ul>
        <li>
          <b>Railway</b> (United States): hosts the site, the database, server logs and backups.
        </li>
        <li>
          <b>Anthropic</b> (United States): runs the AI model (Claude) for the AI features. Under its commercial terms, Anthropic does not use this data to train its
          models.
        </li>
        <li>
          <b>Your sign-in provider</b>, Google, Microsoft or GitHub, signs you in under its own privacy policy.
        </li>
        <li>
          <b>Resend</b> (United States), if enabled: emails the operator when someone sends the contact form.
        </li>
      </ul>
      <p>
        These services are outside Israel and the European Union, so your data is transferred to the United States. We use providers that
        commit to protect it under their data processing terms. We never sell your data.
      </p>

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
          Depending on where you live, you may have further rights (for example to object or to complain to a data protection authority:
          in Israel the Privacy Protection Authority, in the EU your local authority). Contact us to exercise them; we answer within 30
          days.
        </li>
      </ul>

      <h2>Minimum age</h2>
      <p>
        You must be at least {SITE.minimumAge} to use {SITE.name}, because players chat with each other. We do not knowingly collect data
        from younger children; if you think a child has an account, contact us and we will delete it.
      </p>

      <h2>Security</h2>
      <p>
        Data is sent over encrypted connections (HTTPS), access to the admin area is limited, and we keep only what the site needs. If a
        data breach puts your data at risk, we will tell you and the authorities as the law requires.
      </p>

      <h2>Changes</h2>
      <p>We will update this page and its date when this policy changes. Significant changes will be announced on the site.</p>
    </LegalPage>
  );
}
