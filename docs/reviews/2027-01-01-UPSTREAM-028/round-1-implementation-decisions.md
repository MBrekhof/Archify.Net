# UPSTREAM-028, implementation round (Gemini): decisions

0 blocking, 4 should-fix, 1 accepted risk. The four are accepted and fixed. There was no separate plan round; the prompt of this round holds the design.

1. *Output through a file link.* The draft now goes beside the delivered path that the receipt names, not beside the link. No test covers a linked output.
2. *The skill on local paths.* `deliver` resolves them from the folder of the draft file, so the skill now says to copy the draft back to the first folder.
3. *The image in the test.* The second patch from the other folder now names a new local image, which has to be read from the first folder.
4. *Test names in the deviations.* They name `ExplainerCommandTests`.
5. *A link with the name of the draft and the same bytes.* Accepted: nobody makes that link by accident, and the next patch refuses with a clear message.
