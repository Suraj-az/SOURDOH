# Security

Please report a security problem privately: open the **Security** tab of this repository and choose **Report a vulnerability**. Don't put it in a public issue. Only the newest version gets fixes.

How SOURDOH protects you:

- Updates are accepted only with a valid signature (ECDSA P-256) and the exact size and SHA-256 it describes.
- The bridge for the browser extension listens on 127.0.0.1 only. You approve an extension once before it can start downloads.
- Logins the extension sends stay in memory. yt-dlp gets them in a temporary file that is deleted when the download ends.
