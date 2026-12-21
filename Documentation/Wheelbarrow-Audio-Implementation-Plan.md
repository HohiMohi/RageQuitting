# Plan wdrożenia dźwięków taczki

Status: propozycja techniczna do zatwierdzenia. Ten dokument nie wdraża zmian ani nie zatwierdza parametrów odsłuchowych.

## Zakres i zachowanie

Uzgodniony zakres obejmuje toczenie, szorowanie przewróconej holowanej taczki, odgłosy ładunku, załadunek i rozładunek, przewrócenie i postawienie, minigrę wylewania oraz trafienia narzędziem. Fizyczne dźwięki są przestrzenne dla słuchaczy w zasięgu. Sygnały interfejsu minigry są dwuwymiarowe i słyszalne wyłącznie dla uczestników.

- Normalnie ustawiona taczka korzysta z jednej pętli toczenia przy prowadzeniu, swobodnym ruchu i holowaniu. Wysokość i głośność zależą od rzeczywistej prędkości. Szorowanie działa podczas aktywnego holowania przewróconej taczki.
- Podczas ruchu co losowe 2–5 sekund odtwarzane są akcenty mokrego betonu albo materiałów stałych. Prędkość i ilość wpływają na częstotliwość oraz głośność. Stwardniały beton z uwięzionym pasażerem traktujemy jako materiał stały. Początkowo występuje jedna nawierzchnia audio.
- Załadunek i rozładunek materiału oraz betonu mają osobne klipy. Wylanie do fundamentu i rozlanie używają wspólnego sygnału wylania. Przewrócenie obejmuje uderzenie korpusu oraz dźwięk rzeczywiście utraconego ładunku, jeśli występuje. Udane postawienie ma własny sygnał.
- Minigra zaczyna się fizycznym skrzypnięciem. Podczas zsynchronizowanego przechyłu słychać pętlę wylewania. Ostrzeżenie i sukces należą do interfejsu uczestników. Krytyczna porażka obejmuje rozlanie i upadek taczki.
- Trafienie narzędziem przez gracza daje dźwięk niezależny od ładunku. Zwykła kolizja z graczem nie daje tego dźwięku. Gdy kolizja kończy się wejściem pasażera, odtwarzamy zaakceptowany załadunek pasażera.

## Propozycje do zatwierdzenia i strojenia

- Pasażer bez betonu sam nie generuje materiałowych grzechotów. Osobny slot wejścia pasażera, ręcznego i automatycznego, domyślnie wskazuje SolidLoad. Zwykłe wysiadanie nie tworzy zdarzenia materiałowego.
- Ostrzeżenie przy wejściu w żółty lub czerwony stan powyżej SynchronizedTolerance (0,15) jest pojedyncze. Powrót do zielonego uzbraja je ponownie z histerezą. Bez dodatkowego sygnału UI porażki.
- Pętla wylewania działa przy dodatnim zsynchronizowanym przechyle i zanika po utracie synchronizacji lub zakończeniu. Końcowy wet unload odtwarza się raz przy rzeczywistym transferze albo rozlaniu, niezależnie od pętli. Sygnał postawienia przypada na udany koniec.
- Parametry bazowe są regulowane w profilu. Tester dobierze krzywe głośności, wysokości i odstępów, w tym wpływ prędkości i ilości 1–3. Pełna partia mokrego lub stwardniałego betonu liczy się jako pełna. Ostateczne wartości i dobór klipów wymagają odsłuchu.
- Zalecamy jednolite przestrzenne brzmienie z regulacją zasięgu bliskiego i dalszego. Lokalne pętle i losowe akcenty ładunku ograniczą ruch sieciowy. Identyczna faza próbek u wszystkich klientów nie jest wymagana. Dyskretne fizyczne zdarzenia powinny być zatwierdzane przez serwer.

## Architektura i ruch

Potwierdzony kontekst projektu to Unity 6000.3.18f1 i NGO 2.12.0. WheelbarrowController.cs w Assets/Scripts/NewScripts zawiera stan ładunku i prędkości około linii 220–280. Speed w liniach 236–238 dotyczy właściciela lub serwera. Zdalny obserwator nie aktualizuje lastAcceptedMotionSnapshot, ponieważ ReceiveMotionSnapshotClientRpc (870–875) przekazuje dane do WheelbarrowPresentationController. Prezentacja przechowuje interpolowaną observedVelocity w prywatnym polu. Należy dodać bezpieczny publiczny odczyt dla audio. PresentedPosition/Rotation są już publiczne. IsRopeTowActive aktualizuje się po stronie fizyki i nie stanowi wiarygodnego źródła na zdalnej replice.

Proponujemy WheelbarrowAudioEmitter oraz WheelbarrowAudioProfile jako ScriptableObject, na wzór NPCAudioEmitter/NPCAudioProfile i Tools/CarryAudio. Profil przechowuje warianty, pitch, gain, tłumienie, zakres i odstępy. Oddzielne AudioSource obsługują pętle i dźwięki jednorazowe 3D oraz UI 2D. Źródła pozostają poza klonowanym Visual. Na obserwatorze pozycję wyznacza prezentacja. Brak klipu jest bezpieczny, a losowanie wariantów unika natychmiastowych powtórek.

Należy wykorzystać istniejący strumień ruchu i skondensować dane uziemienia oraz holowania w bitach lub równoważnych polach. Publiczna telemetria prezentacji przekazuje świeżość i epokę oraz pozycję i prędkość obserwowaną. Prędkość dla toczenia oznacza rzeczywisty ruch w płaszczyźnie przy kontakcie z podłożem. W Free/Driven działa toczenie, w Tipped szorowanie wyłącznie przy aktywnym holowaniu. Spóźnione próbki, teleportacja, zmiana właściciela i utrata świeżości wygaszają dźwięk i resetują historię. Nie zmieniamy fizyki.

Lokalny selector nawierzchni ma fallback Default. FootstepAudioSettings resolver można wykorzystać, jeżeli pasuje do tego zastosowania. Obecnie nie rozróżniamy nawierzchni. Offline oraz host i klienci muszą odtwarzać zdarzenia dokładnie raz. Serwer dedykowany nie odtwarza audio. Dołączający w połowie zaczyna aktualną pętlę bez odtwarzania historii. Disable i despawn zatrzymują źródła i harmonogramy.

## Punkty integracji

Załadunek betonu przechodzi przez TryReceiveConcreteBatch (2925–2931), materiały przez TryLoadResource offline (2938–2945) i LoadResourceServer (2959–2972), rozładunek przez UnloadLastResourceServer (3001–3009). Emitować jawne zdarzenia po zaakceptowanej operacji. UnloadLastResourceServer najpierw usuwa referencję i wywołuje ReleaseFromTransport, a następnie TryGiveFromTransportTo, które może odmówić. Dźwięk rozładunku emitować raz przy rzeczywistej utracie zasobu z taczki, również gdy nieudane podanie kończy się upuszczeniem. Bez zdjęcia zasobu nie emitować dźwięku. Zmiany liczników przy restore, despawn i czyszczeniu pasażera (4196–4215) nie oznaczają załadunku.

TipOver (2247–2259) obsługuje fizykę serwera i zaakceptowany snapshot kierowcy. Zachować rodzaj i ilość ładunku przed ejection/spill. Nie dublować SpillConcrete (3213) ani SpillAllCargo (3538), które bywają używane również przy despawn. Postawienie kończy się w 3321–3331, a CancelRighting wraca do Tipped bez sygnału sukcesu. TryCompletePassengerBoarding (2745–2765) jest wspólnym punktem po zatwierdzeniu ręcznego i automatycznego wejścia.

WheelbarrowPouringMinigame.cs w 352–375 wyznacza synchronizację 0,15 i stan krytyczny powyżej 0,35 utrzymany przez 0,6 s. Dźwięk przechyłu reprezentuje chwilowe wylewanie, bez zmiany mechaniki. Complete(true) ustawia Success przed ConsumeConcreteLoad i TryAcceptConcreteLoad w BridgeConstructionSite (865–884). Sygnał sukcesu UI i wspólny wet unload emitować dopiero po potwierdzonym transferze, gdy TryAcceptConcreteLoad zwróci true. Sam stan Success nie wystarcza. Przed ReleasePlayers zachować unikalne ID uczestników, również gdy w trybie solo oba są takie same. RPC UI trafia tylko do nich. Anulowanie i rollback nie emitują sukcesu. Sekwencja krytyczna 400–448 kończy się w 532–547, rollback w 559–588. Fizyczne rozlanie i upadek emitować po potwierdzonym zakończeniu, bez duplikatów. Zatrzymać pętlę przy cancel i despawn, resetować ostrzeżenie przy nowej sesji.

PlayerActionController.cs 1430–1443 zawiera fallback trafienia solid wyłącznie dla sześciu IsPilotTool. Taczka nie implementuje IDamageable, a Hammer/Weapon mają osobną ścieżkę legacy. Uwzględnić oba wejścia tylko dla kompatybilnego narzędzia i rzeczywistego kontaktu. Serwer sprawdza gracza, item, punkt trafienia, najbliższy kontakt, zasięg i LOS zgodnie z istniejącymi walidacjami. Nie zmieniać obrażeń. Brak dźwięku przy pudle lub trafieniu innego obiektu. Gdy fallback i ścieżka dedykowana wykryją ten sam kontakt, odtworzyć dokładnie jeden dedykowany sygnał.

## Partie wdrożenia

1. **Profil i ruch.** Dodać emitter, profil, telemetrię w WheelbarrowPresentationController oraz integrację WheelbarrowController w Assets/Scripts/NewScripts. Pętle, nawierzchnia i akcenty ładunku. Testy ruchu Free/Driven/Tipped, holowania, zatrzymania bez zaległych akcentów, teleportu, starej próbki i handoff właściciela.
2. **Akcje taczki.** Jawne zaakceptowane zdarzenia załadunku, rozładunku, pasażera, przewrócenia i postawienia w WheelbarrowController. Testy odrzucenia transferu, utraty ładunku, cancel postawienia, despawn oraz braku podwójnego audio.
3. **Minigra.** Integracja WheelbarrowPouringMinigame i BridgeConstructionSite. Testy synchronizacji, ponownego uzbrojenia ostrzeżenia, sukcesu transferu, anulowania, krytycznego upadku i rollback. Sprawdzić adresatów UI i zatrzymanie pętli.
4. **Narzędzia i assety.** Integracja PlayerActionController, dobór i import zatwierdzonych klipów, kontrola profilu i prefabów. Sprawdzić WheelbarrowSetup tworzący prefab i dock, aby regeneracja zachowała integrację. Testy trafień pilot i legacy, walidacji serwera oraz braku dubli i klipów null.

Każda partia obejmuje offline, hosta, zdalnego kierowcę, obserwatora i late join. Uwzględnić reconnect, timeout, rollback i zmianę właściciela przed oraz po przejęciu. Do iteracji używać ukierunkowanych EditMode/PlayMode, w tym wzorców ToolAudioMultiplayerPlayModeTests i LooseSoilStage6LifecyclePlayModeTests. Po każdej partii i korektach wykonać strict Gameplay bez filtrów z katalogu projektu: .\Tools\AgentHarness\Invoke-UnityPreflight.ps1 -Tier Gameplay -Json. Nie stosować AllowLowerTier do akceptacji. Zapisać status, exit, summary.json, kroki inne niż passed i ograniczenia.

Przed edycją scen, prefabów lub assetów sprawdzić unity status oraz command discovery dla D:\Programy\UnityProjects\RageQuitting. Przy dostępnym Editorze używać Pipeline, sprawdzić aktywne sceny i nie edytować ręcznie YAML. Zweryfikować generator WheelbarrowSetup. Kryterium gry testowej obejmuje faktyczny odsłuch przez zdalnego obserwatora podczas jazdy remote, ruchu Free i holowania Tipped, także po zmianie authority i late join. Stojąca taczka milczy. Ostateczna akceptacja odsłuchowa należy do użytkownika, najlepiej w sesji dwu- lub trzyosobowej.

## Materiały i źródła

Poniższe kandydatury oceniono na podstawie opisów i licencji. Nie pobrano ani nie odsłuchano nagrań. Pierwszeństwo mają CC0. FreeSound wymaga logowania do pobrania. Przed importem sprawdzić warunki konkretnego pliku i zachować nazwę, autora, URL oraz licencję w Credits wraz z plikiem licencji.

- [Garden Freesound](https://freesound.org/people/16GPanskaKomarkova_Marina/packs/27928/) CC0, 04-1 Garden wheelbarrow jako kandydat toczenia.
- [kyles rolling/rattle](https://freesound.org/people/kyles/sounds/637987/) CC0, mono około 55 s. [BigSoundBank](https://bigsoundbank.com/squeaky-wheelbarrow-3-s2518.html) CC0, rzeczywiste skrzypienie mono około 30 s, możliwa pętla po przycięciu.
- [CHallSmith metal](https://freesound.org/people/CHallSmith/packs/46349/) CC0, uderzenia, szorowanie i grzechot. [Sheyvan stone](https://beta.freesound.org/people/Sheyvan/packs/31936/) CC0, 30 nagrań kamienia i żwiru.
- [FilmCow Vol 3](https://filmcow.itch.io/filmcow-sfx-3) Beads & Sand i Slime, name-your-price. Strona dopuszcza gry komercyjne bez atrybucji. Własna licencja, nie CC0. Sprawdzić PDF przed importem.
- [Soundza Water Slime and Mud](https://soundza.com/packs/water-slime-and-mud-sfx) 193 WAV, deklarowane CC0 i użycie komercyjne, kandydat do wet slosh, load i pour. [Thick broth](https://freesound.org/people/samuelcable/sounds/393494/) CC0, pomocniczy one-shot.
- [Dustyroom](https://dustyroom.com/free-casual-game-sounds/) 50 CC0, kandydaci UI. Istniejące Kenney metal/light/heavy w Assets/Audio/Tools mają lokalny KENNEY_LICENSE.txt CC0. [Kenney Impact Sounds](https://kenney.nl/assets/impact-sounds) strona blokowała dostęp robotów, potwierdzenie lokalne.

Przygotować krótkie płynne pętle mono dla 3D, wyrównać poziomy i sprawdzić zmęczenie powtórzeniami. Dobór warstw i konkretnego brzmienia pozostaje do odsłuchu.

Dokumentacja techniczna wspiera sterowanie pitch i przestrzennością [Unity Audio Source](https://docs.unity.com/en-us/engine/6000.3/manual/audio/reference/class-audio-source/source-reference). [Random Container](https://docs.unity.com/en-us/engine/6000.3/manual/audio/random-container/ui) stanowi przykład wariantowania. [NGO RPC i NetworkVariable](https://mp-docs.dl.it.unity3d.com/netcode/current/learn/rpcvnetvar/) opisuje różnicę między zdarzeniami i stanem dla późnych klientów. [FMOD parameters](https://fmod.com/docs/2.04/studio/parameters-reference.html) pokazuje wzorzec parametru prędkości bezwzględnej. FMOD nie jest planowany.