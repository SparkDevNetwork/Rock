---
name: email-check
description: >-
  Catch and check the emails a local Rock test site sends. Saves each email as EML, JSON, and HTML
  instead of delivering it, finds common problems (leftover Lava, bad links, missing alt text), and
  takes pictures of it in classic Outlook and in a browser at desktop and phone widths.
  Use when the user says "check this email", "test the email", "what does this email look like in
  Outlook", "catch the emails", or "/email-check", or after a change to anything that builds or sends
  email. Also works on one .eml file. Do NOT use for: SMS or push messages, or a live site.
argument-hint: "[what to send or check, e.g. 'the RSVP reminder email' or a path to an .eml file]"
compatibility: Requires Node 22 or later. Changing a site's settings needs sqlcmd. The Outlook picture needs Windows with classic Outlook.
---

# Email Check

You are checking emails the way a careful tester would: send the real email from Rock, read what came out, and look at it.

**Input:** $ARGUMENTS

Run every command from the repo root. Saved files go in `.email-check/`, which Git ignores.

## Hard rules

1. **Local test sites only.** Never change the email settings of a site that other people use.
2. **Always put the settings back.** Run `restore` before you finish, even when the test failed.
3. **Check the email that was sent.** Do not check the template, or HTML you wrote yourself. Rock changes the HTML when it sends.
4. **Never request the links in an email.** An unsubscribe link can work on the first request.
5. **Only Outlook can show an Outlook problem.** Microsoft Word and a browser are not stand-ins. Word shows some images at double size when Outlook shows them correctly. If you did not see the email in Outlook, say "not checked in Outlook".
6. **Keep saved emails private.** They can hold personal details and password reset links. Do not commit them or upload them.

## If you only have an .eml file

Skip to step 4 after this command. It prints the email's folder.

```bash
node .claude/skills/email-check/scripts/save-email.js "<file.eml>" --site <site address>
```

Leave out `--site` when there is no running site. Pictures stored in Rock then stay as links.

## Steps

### 1. Start the catcher

Run it in the background, and leave it running.

```bash
node .claude/skills/email-check/scripts/catch-mail.js --port 2525 --site http://localhost:6229
```

1. `--site` is the address of the test site. The catcher reads pictures from it, so that the saved emails show them without the site.
2. If the port is in use, pick another one, and use the same one in step 2.

### 2. Point the test site at it

Find the server and database in the site's `RockWeb/web.ConnectionStrings.config`. Read only those two values.

```bash
node .claude/skills/email-check/scripts/mail-settings.js point --server localhost --database <name> --port 2525
```

1. The script refuses a SQL server that is not on this computer.
2. If the database name does not start with `tmp-`, the script stops. Tell the developer the database name, and ask if it is OK to change its email settings. Add `--confirmed <name>` only after they say yes.
3. Restart the site, because Rock keeps these settings in its cache. To restart it, stop and start IIS Express, or update the modified time of `RockWeb/web.config`.

### 3. Send the email

Send it the way a person would: from the block, the workflow, or the job that you are testing. The catcher prints one line for each email: its folder, the recipient, the subject, and the problems.

If nothing arrives, check these in order:

1. The site was restarted after step 2.
2. The communication is approved and not scheduled for later. The **Send Communications** job sends most bulk email.
3. The recipient has an active email address, and their preference allows email.
4. Rock's Exception List.

To find an email later:

```bash
node .claude/skills/email-check/scripts/save-email.js list --to <text> --subject <text> --problems
```

### 4. Read the results

| File | What it is |
|---|---|
| `message.json` | Read this first. Subject, addresses, `problems`, links, images, attachments, plain text, and HTML. |
| `message.eml` | Exactly what Rock sent. |
| `message-embedded-images.eml` | The same email with its pictures built in. Give this one to a person to open. |
| `message.html` | The email in any browser, with its pictures built in. |

1. Each problem has a level. Fix an `error`. Judge a `warning`. An `info` is only a note.
2. `link-localhost` and `link-sample-address` are normal on a test site when they come from the site's public address. They are a problem when someone typed them into the email.
3. `envelope.to` lists everyone the email really went to, including Bcc. The `to` and `cc` values are only what the email shows.
4. The checks do not judge the writing, the layout, or whether a link goes to the right page. Read the email yourself.

The HTML can be long. Read `problems`, `links`, and `images` first, and open the HTML only when you need it.

### 5. Look at it

```bash
node .claude/skills/email-check/scripts/view-in-browser.js <email folder>
powershell -NoProfile -STA -ExecutionPolicy Bypass -File .claude/skills/email-check/scripts/view-in-outlook.ps1 -Folder <email folder>
```

1. These save `message-desktop.png`, `message-phone.png`, and `message-outlook.png` in the email's folder. Open each picture and look at it.
2. Outlook shows a window for a few seconds. Tell the developer before the first one. The script closes only its own window.
3. The subject in the Outlook picture is a one-time code, so the script can find its window. It is not a bug in the email.
4. Exit code 2 means that classic Outlook is not on this computer. Continue without that picture, and say so.
5. Take pictures of one email for each design, not of every copy of the same send.
6. The phone picture shows the layout only. To see the real Gmail or iPhone app, a person must send a copy to a real inbox.

### 6. Put everything back

```bash
node .claude/skills/email-check/scripts/mail-settings.js restore --server localhost --database <name>
```

1. Run this from the same folder as step 2. The old settings are in `.email-check/mail-settings-<database>.json`.
2. Restart the site.
3. Stop the catcher.

**Warning:** after this step, the site sends real email again if it did before.

## Report

Tell the developer:

1. Which emails you checked, and the folder of each one.
2. The problems you found, and which ones you fixed.
3. How it looked in Outlook, on a desktop, and on a phone. Show the pictures.
4. What you did not check, and why.
5. That the email settings are back.
