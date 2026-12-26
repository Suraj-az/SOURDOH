namespace SOURDOH
{
    // The public half of the key that signs updates. tools\new-update-key.ps1 writes it; only updates signed with the private half are accepted.
    static class UpdateKey
    {
        public const string Public = "7ca04d274c5c908c3a2bce55feb73fed681ea2ab15d13a380d01adc00e3dac95b5043f1463c6152ba26f3597c09900e1a23ad1008175f124c65732bbc4de5955";
    }
}
