# Screens

Every screen the flow specs touch. Contradictions between specs about a shared screen are resolved here.

| Screen | Purpose | Flow specs that touch it | States considered |
|---|---|---|---|
| Gallery | Browse followed artists and their works | 01, 03, 08, 19 | empty, loading, error, partial |
| Inline viewer | View, react to and download a work beside a grid | 01, 03, 04, 05, 10, 11, 21 | loading, error, unavailable |
| Fullscreen viewer | View works at full size and step through them | 02 | loading, error, end of list |
| Jobs | Follow, pause, resume, retry and cancel downloads | 03, 07, 08, 17 | empty, loading, error, partial |
| Search | Search artworks, novels and users in tabs | 04, 07 | empty, loading, error, tab limit |
| Rankings | Browse and bulk download ranked works | 05, 07 | loading, error, not published |
| Novel reader | Read novels with series, comments and translation | 06, 07 | loading, error, unavailable, empty comments |
| Novel download options | Pick chapters, formats and language | 07 | partial selection, error |
| Quick Setup | First-run sign-in, folder, content and appearance | 09, 15, 16, 20 | error, skipped |
| Library | Search and manage downloaded files | 10 | empty, loading, missing file |
| History | Revisit viewed and downloaded works by date | 11, 12 | empty, loading, incognito |
| Settings | Configure the app across 11 tabs | 09, 12, 14, 15, 16, 18, 20 | error |
| Dic | Read pixiv Encyclopedia articles | 13 | empty, loading, error, fallback language |
| Hoshi | Chat with a local AI about artworks | 14 | empty, loading, error, model missing |
| Account menu | Switch pixiv accounts | 16 | loading, expired token |
| Batch | Set up recurring downloads | 17 | empty, error |
| Update banner | Download and install updates | 18 | loading, error, ready |
| Pixivision | Read curated articles | 21 | empty, loading, error |
| Discover | Browse recommendations | 21 | empty, loading, error |
| Collections | Browse and download collections | 22 | empty, loading, error |
| Collage | Combine works into one image | 22 | error |
| Analytics | Review viewing and download stats | 19 | empty, loading, error |
| Confirmation dialog | Confirm destructive actions | 16, 20 | cancel, error |
