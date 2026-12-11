// DRAFT. The owner must review this text with a lawyer before relying on it.
// The legal entity that operates FindMyParty is still to be filled in: it comes in as `operatorName`
// (from configuration), and the contact address as `contactEmail` (Legal:ContactEmail).
// Every claim about data below was checked against the API and the app on 11 December 2026.
// When the code changes what is collected, kept or shared, change this text in the same commit.

using System.Text.Encodings.Web;

namespace FindMyParty.Api.Legal;

/// <summary>
/// The Privacy Policy, Terms of Use and Support page as HTML body fragments: headings, paragraphs, lists and links only,
/// no styles or scripts. The page around them (head, style, security headers) is drawn by the caller.
/// </summary>
public static class LegalText
{
    public const string LastUpdated = "11 December 2026";

    private static readonly HtmlEncoder Html = HtmlEncoder.Default;

    public static string PrivacyHtml(string contactEmail, string operatorName)
    {
        var email = Html.Encode(contactEmail);
        var name = Html.Encode(operatorName);
        return $"""
            <h1>Privacy Policy</h1>
            <p><em>Last updated: {LastUpdated}</em></p>
            <p>This policy explains what FindMyParty collects, why, who helps us run the service, how long we keep it, and what you can do about it. FindMyParty is operated by {name} ("we", "us"). If anything here is unclear, write to <a href="mailto:{email}">{email}</a>.</p>

            <h2>The short version</h2>
            <ul>
            <li>We collect what the app needs to work: your account, your passes, your door scans, your friends and your settings.</li>
            <li>Your phone's location is used on your phone to show the map around you. We do not store your GPS location on our servers.</li>
            <li>Friends only see you at a venue after you were scanned in at its door, and only if you turned on "Show me on friends' maps".</li>
            <li>We do not sell your data. We do not use advertising trackers and we do not track you across other apps or websites.</li>
            <li>You can delete your account in the app at any time: Me → Settings → Delete account.</li>
            <li>FindMyParty is for people aged 18 and over.</li>
            </ul>

            <h2>What we collect</h2>
            <h3>Your account</h3>
            <ul>
            <li>Email address, user name (your @handle) and the name you show to others.</li>
            <li>Your password, stored only as a one-way hash. We cannot read it.</li>
            <li>If you sign in with Google or Apple: the identifier that provider gives us for your account, and the email it shares. With Apple, we may also keep an Apple refresh token, stored encrypted, only so that we can revoke FindMyParty's access to your Apple ID when you delete your account.</li>
            <li>Your home city, the music you picked as your taste, your notification switches and when the account was made.</li>
            <li>Who invited you, if you named them.</li>
            </ul>
            <p>There is no profile photo. Pictures in the app (party posters, venue images and sign artwork) are uploaded by hosts, not taken from guests.</p>

            <h3>What you do in the app</h3>
            <ul>
            <li>Parties and venues you save, and venues you follow.</li>
            <li>Passes (bookings) you take: the party, how many people, the price shown, when the spot is held until, and any perk applied. Guest passes you send or receive.</li>
            <li>Door scans: when a pass was scanned, at which party and venue, by which door (for example "Door 1"), how many people came in and the amount the door collected.</li>
            <li>Glow: the points you earned and spent, the perks you claimed, and the night recaps made from your scans.</li>
            <li>Friends: your friend requests and friendships, and your privacy settings ("Show me on friends' maps" and "Invisible tonight").</li>
            <li>Reports you file and people you block, and reports filed about you.</li>
            <li>Signs you hid from your map.</li>
            </ul>

            <h3>Hosts and door staff</h3>
            <ul>
            <li>For hosts: the venue's name, address, map position, opening hours and images; the parties, line-ups, prices and capacity you publish; signs (ads) you book and their text, colours and artwork; and the door logins you create.</li>
            <li>For door logins: a user name and a hashed password, linked to the venue.</li>
            </ul>

            <h3>Your device</h3>
            <ul>
            <li>A push token, if you allow notifications, so we can send you pushes.</li>
            <li>Basic request data our servers see when the app talks to them, such as your IP address. We use it for security (for example, to slow down password guessing) and do not build profiles from it.</li>
            </ul>

            <h2>Location</h2>
            <p>If you allow it, the app reads your phone's location to center the map on you and to show what is near you. This happens on your phone. The app does not send your GPS position to our servers and we do not store it.</p>
            <p>What our servers do know is where you were scanned in: a door scan records the venue. The friends map is built from those door scans, not from GPS. Your friends see you at a venue only if you both turned on "Show me on friends' maps", you have not turned on "Invisible tonight", neither of you blocked the other, and the party is still on.</p>
            <p>You can turn location access off at any time in your phone's settings. The map still works; you just pick the city yourself.</p>

            <h2>Why we use it</h2>
            <ul>
            <li><strong>To run the service you asked for</strong> (performance of a contract): your account, holding spots, scanning you in, Glow, friends, recaps, and showing hosts who is coming.</li>
            <li><strong>To keep people safe and the service secure</strong> (legitimate interest): handling reports, blocks and bans, preventing fraud and abuse, and fixing errors.</li>
            <li><strong>With your permission</strong> (consent): push notifications and your phone's location. You can withdraw either in your phone's settings, and notification types in Me → Settings.</li>
            <li><strong>When the law requires it</strong> (legal obligation): for example, answering a lawful request from an authority.</li>
            </ul>

            <h2>Who helps us run FindMyParty</h2>
            <p>We share data only with service providers that run parts of the service for us, and only what they need:</p>
            <ul>
            <li><strong>Railway</strong>, our cloud hosting provider, runs our servers and database.</li>
            <li><strong>Expo</strong> and <strong>Apple</strong> deliver push notifications. They receive your push token and the text of the push.</li>
            <li><strong>Resend</strong> sends password-reset emails. It receives your email address and the email.</li>
            <li><strong>An S3-compatible image store</strong> (such as Cloudflare R2) holds the images hosts upload.</li>
            <li><strong>Mapbox</strong> draws the map. The Mapbox map in the app may send Mapbox anonymous usage and performance data about the map, under Mapbox's own privacy policy. You can opt out from the map's "i" (attribution) button.</li>
            <li><strong>Google</strong> and <strong>Apple</strong>, if you choose to sign in with them.</li>
            <li><strong>Sentry</strong>, if we turn on error reporting, receives technical reports about server errors. We configure it not to send personal data on purpose; an error report may still contain technical details of the failed request.</li>
            </ul>
            <p>Other people in the app see what the app shows them: your name and handle to people who search for you or are your friends, and your name to the host and door staff of a party you hold a pass for.</p>
            <p>We may disclose data if the law requires it, or to protect someone's safety.</p>

            <h2>How long we keep it</h2>
            <ul>
            <li>Your account data: until you delete your account.</li>
            <li>Sign-in sessions: a session token lasts up to 30 days, and is cleared when you log out or it is replaced.</li>
            <li>Password-reset links: they work for two hours and are then removed.</li>
            <li>Server logs: kept for a short time for security and troubleshooting.</li>
            </ul>
            <p>When you delete your account we delete the account itself, your passes, saved items, followed venues, friendships and friend requests, blocks, Glow points, perks and recaps, push tokens and Apple or Google sign-in links. Some records stay, without your identity:</p>
            <ul>
            <li>Door-scan records stay without your name, so a venue's totals for a night still add up.</li>
            <li>Reports filed about you stay, so that our moderators can keep people safe. Reports you filed about others stay without your identity.</li>
            <li>If your account was banned, we keep a one-way hash of your email address and sign-in identifier. It cannot be turned back into your email; we use it only to stop a banned person from signing up again.</li>
            </ul>

            <h2>Your rights</h2>
            <p>You can ask us for a copy of your data, to correct it, to delete it, or to stop or limit how we use it, and you can object to uses based on our legitimate interest. Most of this you can do yourself in the app; for the rest, write to <a href="mailto:{email}">{email}</a>. We answer within 30 days.</p>
            <p>You can also complain to a data protection authority. In Montenegro, that is the Agency for Personal Data Protection and Free Access to Information. If you live in the EU, you can complain to the authority where you live.</p>

            <h2>Deleting your account</h2>
            <p>In the app: <strong>Me → Settings → Delete account</strong>. It happens at once and cannot be undone. If you cannot sign in, write to <a href="mailto:{email}">{email}</a> from the address on your account.</p>

            <h2>No selling, no tracking</h2>
            <p>We do not sell or rent your personal data. We do not show third-party ads based on you, we do not use advertising identifiers, and we do not track you across other companies' apps or websites. Signs in the app are booked by venues and are the same for everyone in a city.</p>

            <h2>Children</h2>
            <p>FindMyParty is only for people aged 18 and over. We do not knowingly collect data from anyone younger. If you believe someone under 18 has an account, tell us and we will delete it.</p>

            <h2>Security</h2>
            <p>Data travels encrypted between the app and our servers. Passwords and session tokens are stored only as hashes. No system is perfectly secure; if a breach affects you, we will tell you and the authorities as the law requires.</p>

            <h2>Changes</h2>
            <p>If we change this policy, we will update the date at the top. If the change is significant, we will tell you in the app first.</p>

            <h2>Contact</h2>
            <p>{name}</p>
            <p>Email: <a href="mailto:{email}">{email}</a></p>
            <p>See also our <a href="/terms">Terms of Use</a> and <a href="/support">Support</a>.</p>
            """;
    }

    public static string TermsHtml(string contactEmail, string operatorName)
    {
        var email = Html.Encode(contactEmail);
        var name = Html.Encode(operatorName);
        return $"""
            <h1>Terms of Use</h1>
            <p><em>Last updated: {LastUpdated}</em></p>
            <p>These terms are an agreement between you and {name} ("we", "us"), which operates FindMyParty. By creating an account or using the app you agree to them. If you do not agree, do not use FindMyParty.</p>

            <h2>1. Who can use FindMyParty</h2>
            <p>You must be at least 18 years old. By using the app you confirm that you are. Some parties have a higher age limit set by the venue; the venue checks it at the door.</p>

            <h2>2. Your account</h2>
            <ul>
            <li>Give true information and keep it up to date. One person, one account.</li>
            <li>Do not pretend to be someone else, and do not pick a name or handle that is offensive or misleading.</li>
            <li>Keep your password to yourself. You are responsible for what happens on your account.</li>
            <li>Tell us at once if you think someone else is using your account.</li>
            </ul>

            <h2>3. Zero tolerance for objectionable content and abusive users</h2>
            <p>FindMyParty has <strong>zero tolerance</strong> for objectionable content and abusive behaviour. You must not post, send or book anything, or behave in any way, that is:</p>
            <ul>
            <li>harassment, bullying, threats or intimidation;</li>
            <li>hateful or discriminatory, including on the basis of race, ethnicity, nationality, religion, sex, gender identity, sexual orientation, disability or age;</li>
            <li>sexually explicit, or sexual content involving anyone under 18 in any form;</li>
            <li>violent, or encouraging violence or self-harm;</li>
            <li>illegal, or promoting illegal activity, including the sale of drugs or weapons;</li>
            <li>spam, scams or misleading information;</li>
            <li>impersonation of another person, venue or brand;</li>
            <li>an attempt to break, overload, scrape or get around the security of the service.</li>
            </ul>
            <p>This applies to names, handles, report notes, party and venue details, line-ups, images and signs.</p>

            <h2>4. Reporting and blocking</h2>
            <ul>
            <li>You can <strong>report</strong> a person, a party, a venue or a sign from inside the app.</li>
            <li>You can <strong>block</strong> a person. Neither of you will then find or see the other, and you stop being friends.</li>
            <li>We review reports <strong>within 24 hours</strong>. We remove content that breaks these terms and suspend or permanently ban the accounts responsible. A banned person may not create a new account.</li>
            <li>If you see something that puts someone in immediate danger, contact the local emergency services first.</li>
            </ul>

            <h2>5. Hosts and venues</h2>
            <p>If you host parties or run a venue on FindMyParty:</p>
            <ul>
            <li>You are solely responsible for your events and your venue: what you publish (dates, prices, capacity, line-ups, images), the door policy, age checks, the safety of guests, licences and permits, and following the law.</li>
            <li>Your information must be accurate. Cancel a party in the app as soon as you know it will not happen.</li>
            <li>You are responsible for the people you give door logins to.</li>
            <li>Signs (ads) you book are reviewed by us before they appear, and we may refuse or remove them. Sign prices are shown when you book.</li>
            </ul>
            <p>We are not the organiser of any party and are not responsible for what happens at an event.</p>

            <h2>6. Passes and payment</h2>
            <ul>
            <li>A pass holds a spot at a party. It is not a paid ticket.</li>
            <li>You pay at the door, directly to the venue, at the price shown in the app. FindMyParty does not take payment for entry and does not handle refunds; questions about payment go to the venue.</li>
            <li>A pass holds your spot only until the time shown on it. After that the spot may go back to the door.</li>
            <li>Entry is always up to the venue, which may refuse entry under its own door policy.</li>
            <li>Do not take passes you do not mean to use, and do not resell passes.</li>
            </ul>

            <h2>7. Glow and perks</h2>
            <p>Glow points are a reward for going out. They have no cash value, cannot be sold or transferred, and cannot be exchanged for money. We may change how Glow is earned or spent, or end it, and we may remove points gained by abuse. Perks are provided by venues and sponsors, which are responsible for honouring them.</p>

            <h2>8. Sample content</h2>
            <p>While FindMyParty grows, the app may show sample venues, parties, people and signs so you can see how it works. They may not be real events.</p>

            <h2>9. Your content</h2>
            <p>You keep the rights to what you upload or write. You give us a licence to store, show and adapt it (for example, resize an image) as needed to run and promote FindMyParty. You confirm you have the right to upload it.</p>

            <h2>10. The service</h2>
            <p>FindMyParty is provided "as is" and "as available". We work to keep it running and correct, but we do not promise that it will always be available, error-free, or that information from hosts is accurate. We may change, pause or end features.</p>

            <h2>11. Limitation of liability</h2>
            <p>To the extent the law allows, we are not liable for indirect or consequential loss, for loss of profit or data, or for anything that happens at an event or venue. Nothing in these terms limits liability that cannot be limited by law, such as for death or personal injury caused by negligence, or for fraud.</p>

            <h2>12. Ending your use</h2>
            <ul>
            <li>You can stop at any time and delete your account in the app: Me → Settings → Delete account.</li>
            <li>We may suspend or close your account, or remove your content, if you break these terms, if the law requires it, or to protect other people.</li>
            </ul>

            <h2>13. Changes to these terms</h2>
            <p>We may update these terms. We will change the date at the top, and tell you in the app before a significant change takes effect. If you keep using FindMyParty after that, you accept the new terms.</p>

            <h2>14. Law and disputes</h2>
            <p>These terms are governed by the law of Montenegro. Disputes go to the competent courts in Podgorica, unless the law of the country where you live as a consumer gives you the right to go to court there.</p>

            <h2>15. Contact</h2>
            <p>{name}</p>
            <p>Email: <a href="mailto:{email}">{email}</a></p>
            <p>See also our <a href="/privacy">Privacy Policy</a> and <a href="/support">Support</a>.</p>
            """;
    }

    public static string SupportHtml(string contactEmail, string operatorName)
    {
        var email = Html.Encode(contactEmail);
        var name = Html.Encode(operatorName);
        return $"""
            <h1>FindMyParty Support</h1>
            <p>We are here to help with your account, passes, the door, Glow, or anything that went wrong.</p>

            <h2>Contact us</h2>
            <p>Email <a href="mailto:{email}">{email}</a>. We usually answer within one working day. Write from the email address on your account if you can, and tell us your @handle.</p>

            <h2>Delete your account</h2>
            <ol>
            <li>Open the <strong>Me</strong> tab.</li>
            <li>Open <strong>Settings</strong>.</li>
            <li>Tap <strong>Delete account</strong> and confirm.</li>
            </ol>
            <p>Your account is deleted at once and cannot be restored. If you cannot sign in any more, email us from the address on your account and we will delete it for you. Read what is deleted and what is kept in our <a href="/privacy">Privacy Policy</a>.</p>

            <h2>Report someone or something</h2>
            <ul>
            <li><strong>A person:</strong> open their row (on Friends, in a friend request or in search results) and tap <strong>Report</strong>. Pick a reason and add a note if you like.</li>
            <li><strong>A party, a venue or a sign:</strong> use <strong>Report</strong> in its menu.</li>
            </ul>
            <p>We review every report within 24 hours. Content that breaks our <a href="/terms">Terms of Use</a> is removed, and accounts responsible are suspended or banned. You can also email us at <a href="mailto:{email}">{email}</a>. If someone is in danger, contact the local emergency services first.</p>

            <h2>Block someone</h2>
            <p>Open the person's row and tap <strong>Block</strong>. Blocking ends your friendship, and neither of you will find or see the other in the app. You can report and block the same person.</p>

            <h2>Passes and payment</h2>
            <p>A pass holds your spot until the time shown on it. You pay at the door, directly to the venue. Questions about prices, entry or refunds go to the venue.</p>

            <h2>Legal</h2>
            <ul>
            <li><a href="/privacy">Privacy Policy</a></li>
            <li><a href="/terms">Terms of Use</a></li>
            </ul>
            <p>FindMyParty is operated by {name}.</p>
            """;
    }
}
