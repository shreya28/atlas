import { Link } from 'react-router'
import { Logo } from '@/components/brand/Logo'

/**
 * Plain-language summary of what the code actually does with personal data (DPDP Act, 2023).
 * DRAFT: must be reviewed by a qualified lawyer before Atlas is offered to the public.
 */
export function PrivacyPage() {
  return (
    <div className="min-h-dvh bg-paper">
      <div className="mx-auto max-w-2xl px-5 py-8 sm:py-14">
        <Link to="/" aria-label="Atlas home">
          <Logo />
        </Link>
        <main className="mt-12">
          <h1 className="font-display text-display-md text-ink">Privacy and terms</h1>
          <p className="mt-4 rounded-md border border-line-strong bg-raised px-4 py-3 text-sm text-ink">
            Draft for review. This page describes how Atlas handles your data today. It has not yet been reviewed by a lawyer and will be
            replaced by the final notice before public launch.
          </p>

          <div className="mt-10 space-y-8 text-ink [&_h2]:text-lg [&_h2]:font-medium [&_li]:mt-1.5 [&_p]:mt-2 [&_p]:text-ink-muted [&_ul]:mt-2 [&_ul]:list-disc [&_ul]:pl-5 [&_ul]:text-ink-muted">
            <section>
              <h2>What we collect</h2>
              <ul>
                <li>Your email address and a one-way hash of your password, to run your account.</li>
                <li>What you choose to add: name, profile address, bio, home city, photo and travel preferences.</li>
                <li>Places you save, the collections you make, and places you mark as visited (with the year, if you give one).</li>
                <li>
                  Trips you plan: their dates, places, day plans, stays and journeys with any booking references, packing lists, reminders, and
                  documents you upload such as tickets or visas.
                </li>
                <li>Expenses you add to a trip: what was bought, when, for how much, who paid, who shares it, notes, payments between you, and the trip’s budget. We never ask for card or bank details, and Atlas moves no money.</li>
                <li>Journals, photos, videos and albums you add, with their dates, captions and the places you name.</li>
                <li>If you travel with others: the ideas, votes and messages you add to a shared trip, notifications about it, and the email addresses you send invitations to. We delete an invitation 30 days after it was sent.</li>
                <li>What you do in the community: posts, guides, itineraries, comments, likes, what you save, collections, whom you follow or block, and what you report.</li>
                <li>Plans you make in the trip planner: what you asked for, the plan and its changes, your chat about it, and when AI was used.</li>
                <li>When you agreed to these terms and this notice, and to the use of AI, and which version.</li>
                <li>Security records of sign-ins and account changes. We keep a scrambled code instead of your network address.</li>
              </ul>
            </section>
            <section>
              <h2>How we use it</h2>
              <p>
                Only to provide Atlas to you: signing you in, showing your profile the way you set it, emailing you about your account,
                emailing the trip reminders you set, at the time you choose, and emailing the people you invite to a trip, with your name and the
                trip’s name and start date. We don’t sell your data or use it for advertising.
              </p>
            </section>
            <section>
              <h2>Who can see it</h2>
              <p>
                Your profile is private unless you make it public. A public profile shows your name, profile address, photo, bio, home city,
                how many people you follow and are followed by, and what you share in the community. Your email address is never shown to other travellers.
              </p>
              <p>
                You are listed under Travellers only if you ask for it. Then people with an account can find you by name, address and city, and see your
                travel styles.
              </p>
              <p>
                A trip is yours alone until you invite someone. Everyone on a shared trip can see its plan, stays and journeys with their
                booking references, packing list, expenses, budget and balances, ideas, votes and messages, the names of the people on it, and who has it open right now.
                Reminders stay your own. If you leave, or are removed, the files you added and your reminders are deleted; your messages and
                ideas stay on the trip unless you delete them or your account.
              </p>
              <p>
                Shared expenses you are part of stay too, so that everyone’s balance remains right. If you delete your account, your name and
                account are taken out of them and the others see “Former member”. Text someone typed about an expense stays as it is.
              </p>
            </section>
            <section>
              <h2>The community</h2>
              <p>
                For each post, guide, itinerary and collection you choose who sees it: everyone, with or without an account; the people who
                follow you; or only you. Anyone can follow a public profile, so followers are a smaller circle and not a secret one. If you
                make your profile private again, everything you shared is hidden at once. Others may have made copies before that.
              </p>
              <p>
                An itinerary made from a trip leaves out its dates, times, costs, notes, stays, bookings and people, and you read it through
                before it is posted. Photos in a post are copies without the place they were taken. Deleting a photo from your memories doesn’t
                delete the copy in a post; deleting the post does.
              </p>
              <p>
                Others can see your comments and how many people liked a post, but not who liked or saved it, or whom you follow. People you
                follow can see that you do. Someone you block isn’t told.
              </p>
              <p>
                If something is reported, a moderator can see it, also if it was shared with followers only, and can remove it or pause a
                person’s part in the community. We tell the person what was decided, but not who reported it. We don’t send what you write in
                the community to AI companies.
              </p>
            </section>
            <section>
              <h2>Maps</h2>
              <p>
                Map images come from OpenFreeMap, using OpenStreetMap data. To draw a map, your browser asks their servers for the area on
                screen, so they see your network address and that area, as any website you visit would. We send them nothing about your
                account, and your saved and visited places are drawn by your browser, not sent to them.
              </p>
            </section>
            <section>
              <h2>Weather and travel advice</h2>
              <p>
                Forecasts come from Open-Meteo. Our servers ask for the places in our catalogue, so Open-Meteo learns which places those are and
                nothing about you or your trips. Links to government travel advice open on the government’s own site, under its own rules.
              </p>
            </section>
            <section id="ai">
              <h2>AI in the trip planner and assistant</h2>
              <p>
                If you agree, the planner sends your destination, dates, number of travellers, budget, interests, notes, plan and chat messages
                to outside AI companies, only to make or change your plan. Their servers may be outside India. They may keep what we send, use
                it to improve their services, and have people read it. We don’t send your name, email address or account.
              </p>
              <p>
                If you ask the assistant about a saved trip, we send your question, your last few messages, and that trip’s name, dates, places
                and planned items with their times and costs. We don’t send its notes, booking references, stays, journeys, documents or
                expenses. The assistant doesn’t work on trips with other people, because they haven’t agreed. It can’t change anything
                itself: you confirm each change it suggests. Your conversation is kept until you clear it or delete the trip.
              </p>
              <p>
                This is for people aged 18 or over, and it’s your choice: without it you can still make plans from our own catalogue. You can
                stop at any time in Settings. That ends any further sending, but we can’t call back what was already sent.
              </p>
            </section>
            <section>
              <h2>Trip documents</h2>
              <p>
                Documents you upload to a trip are stored privately. Only you can open them, unless you choose to share one with the people
                on that trip. We keep them exactly as you uploaded them and never show them publicly. Don’t upload card or bank details; a booking reference is enough. Each file can be up
                to 10 MB, with 200 MB in all.
              </p>
            </section>
            <section>
              <h2>Photos</h2>
              <p>
                We crop and re-save every profile photo, which removes hidden details such as the camera and the place it was taken.
              </p>
              <p>
                Photos in your memories are re-saved in the same way, and the original isn’t kept. The place is kept only if you ask for it, and
                only you can see it. In videos we wipe the recorded place, the device details and any location track.
              </p>
              <p>
                Your journals, photos, videos and albums are yours alone. If you share a journal or album with a trip, the people on that trip
                can see it, with the photos in it, for as long as you are both on the trip. We don’t send any of them to AI companies.
              </p>
              <p>
                So that you can search your memories by meaning, a program on our own computers reads your journal entries, captions and place
                names and keeps a search index of them. It doesn’t look at the photos and videos themselves. Only your own searches use the
                index, we don’t keep what you search for, and what you delete is deleted from the index too.
              </p>
            </section>
            <section>
              <h2>Your choices</h2>
              <ul>
                <li>Download a copy of your data at any time from Settings.</li>
                <li>Delete your account from Settings. This removes your profile, photo, preferences, saved and visited places, collections, plans, journals, photos, videos, albums, trips with their documents and reminders, everything you did in the community, what you added to other people’s trips, and sign-in straight away.</li>
              </ul>
            </section>
            <section id="terms">
              <h2>Terms of use</h2>
              <ul>
                <li>Keep your password to yourself and tell us if you think someone else has used your account.</li>
                <li>Only upload photos and text you have the right to share, and nothing unlawful or abusive. Ask people before you share a photo of them.</li>
                <li>No spam, harassment, hate, sexual content, threats, other people’s private details or dangerous falsehoods in the community. Moderators remove them.</li>
                <li>Guides and itineraries are the opinion of the person who wrote them.</li>
                <li>Travel information in Atlas is guidance. Check opening times, prices and entry rules before you rely on them.</li>
              </ul>
            </section>
            <section>
              <h2>Open-source software</h2>
              <p>
                Atlas is built with the work of many others. Here are the licences of{' '}
                <a href="/licences.txt" className="text-forest underline underline-offset-4">
                  the software
                </a>{' '}
                and{' '}
                <a href="/font-licences.txt" className="text-forest underline underline-offset-4">
                  the fonts
                </a>{' '}
                on this website.
              </p>
            </section>
            <section>
              <h2>Contact</h2>
              <p>[CONFIRM: grievance officer name and contact address]</p>
            </section>
          </div>
        </main>
      </div>
    </div>
  )
}
