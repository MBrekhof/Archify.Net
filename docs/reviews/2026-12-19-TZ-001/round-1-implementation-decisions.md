# TZ-001, round 1 (implementation): decisions

Mistral Vibe, 10.9 minutes, 1,105,633 tokens (951,808 of the input cached). BLOCKING 0, SHOULD-FIX 0, ACCEPTED-RISK 2.
There was no separate plan round: the survey and the 434-zone measurement served as the design.

1. **The startup probe skips `ucal_getTimeZoneTransitionDate`.** Taken: probed as well, so a missing export gives "no ICU".
2. **A zone with no or late `TimeZoneInfo` rules could send dates after 2022 to ICU's older data on another Windows build.**
   Taken: ICU is never asked about dates from 2023-01-01 on for an id `TimeZoneInfo` knows. The sweep over 434 ids and 351,045
   rows gives the same counts with and without this limit on this machine.
