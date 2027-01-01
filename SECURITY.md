# Security

Smart Ledger holds people's financial records, so please report a security problem privately.

**Don't open a public issue for it.**  On the repository's **Security** tab, choose **Report a vulnerability**.  Say what you found, how to repeat it, and which version you have.  The version is at the top of the menu.

Never send real financial data, backups, or passwords.  The practice company is enough to show most problems.

Only the latest release gets fixes.

## What to expect from it

- It answers only to the computer it's installed on, not to your network or the internet.
- Its data folder is closed to other people who use the computer.  On Windows it runs under its own account.  On a Mac it runs as you, so other programs you run could open your books, as they could any file of yours.
- Your books aren't encrypted on the disk, so use BitLocker on Windows or FileVault on a Mac.  Copies of your backups can be locked with a password.
- It goes online only to look for a new version, which you can turn off, to send email you've set up, and to get bank activity if you connect your bank.
- Everyone you give a sign-in to can see and change all of the books.  Only the person who set them up can add or remove people.

## What was checked

This was last done for version 0.9.0, by the people who build it.  **It doesn't replace a review by someone from outside.**

| What could go wrong | What was checked |
|---|---|
| Someone reaches it from another computer | It listens only to its own computer, and refuses requests that use any other name for it. |
| A website you visit uses it behind your back | Every change needs a token that only its own pages have.  A test tries every address that changes something without one. |
| Someone opens it without signing in | A test tries every address without signing in. |
| Someone guesses a password | Five wrong tries lock the account for a while.  Passwords are stored scrambled, so they can't be read back. |
| A person you removed stays signed in | They're signed out within about a minute, and so is anyone whose password you reset. |
| Text in your books runs as code | Pages only run the app's own scripts.  Nothing from a customer, bank, or file is treated as code, or as a formula in Excel. |
| A harmful file is opened | Receipts are recognized by what's in them, not their name.  Files that unpack to something huge are refused. |
| A tampered backup is restored | It's checked first, and refused if it's damaged, from another program, or has anything hidden in it. |
| Saved passwords are stolen | Email, bank, and backup passwords are locked to this computer.  On a Mac, the key is in your Keychain.  If it can't be kept there, the passwords aren't kept either. |
| A payment link leads somewhere unsafe | Only full `https` addresses are accepted. |
| Nonsense is sent to it | About 14,000 made-up requests went to 355 addresses.  Two far-off dates caused an error, which is fixed, and the books still balanced. |
| A part made by others has a known problem | The parts it's built from were compared with the public lists of known problems.  None were found. |

What it can't protect against: someone who can sign in to the computer as an administrator, or other harmful software already on the computer.
