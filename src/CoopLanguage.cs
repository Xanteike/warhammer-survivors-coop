using System;
using System.Collections.Generic;
using I2.Loc;

namespace WarhammerCoop;

internal static class CoopLanguage
{
    internal static string Code => LocalizationManager.CurrentLanguageCode ?? "";
    private static string _language="";
    private static readonly Dictionary<string,string> Terms=new(StringComparer.Ordinal);
    private static readonly Dictionary<string,string> Translated=new(StringComparer.Ordinal);

    private sealed record Template(string Key,string Prefix,string Between,string Suffix,bool HasSecond);
    private static readonly Dictionary<char,List<Template>> Formats=new();
    private static readonly Dictionary<string,(string Term,string A,string B)> Captions=new();
    private static void AddFormat(string key,string pattern)
    {
        int first=pattern.IndexOf("%0",StringComparison.Ordinal);
        if(first<0)return;
        int second=pattern.IndexOf("%1",StringComparison.Ordinal);
        if(second>=0&&second<first+2)return;
        string prefix=pattern.Substring(0,first),suffix=pattern.Substring(second>=0?second+2:first+2);
        string between=second>=0?pattern.Substring(first+2,second-first-2):"";
        if(prefix.Length+suffix.Length+between.Length<2||second>=0&&between.Length==0||
            prefix.Contains('%')||between.Contains('%')||suffix.Contains("%2",StringComparison.Ordinal))return;
        char initial=prefix.Length==0?'\0':prefix[0];
        if(!Formats.TryGetValue(initial,out var group))Formats[initial]=group=new List<Template>();
        group.Add(new Template(key,prefix,between,suffix,second>=0));
    }
    internal static string TermFor(string value)
    {
        if(string.IsNullOrWhiteSpace(value))return "";
        string language=LocalizationManager.CurrentLanguage??"";
        if(language.Length==0)return "";
        if(language!=_language)
        {
            var sources=LocalizationManager.Sources;
            if(sources==null||sources.Count==0)return "";
            Terms.Clear();Translated.Clear();Formats.Clear();Captions.Clear();
            foreach(var source in sources)
            {
                int index=source.GetLanguageIndex(language);
                if(index<0)continue;
                var characterKeys=new List<string>();
                var smartTerms=new List<(string Key,string Pattern)>();
                foreach(var entry in source.mTerms)
                {
                    if(entry==null||entry.Languages==null||index>=entry.Languages.Length)continue;
                    string display=entry.Languages[index];
                    if(string.IsNullOrEmpty(display))continue;
                    if(display.Contains("{[",StringComparison.Ordinal))smartTerms.Add((entry.Term,display));
                    AddFormat(entry.Term,display);
                    if(entry.Term=="lang/ws_treasure_found_level")AddFormat("@level",display+"%0");
                    if(entry.Term.StartsWith("characterLang/",StringComparison.Ordinal)&&entry.Term.EndsWith("}charName",StringComparison.Ordinal))
                        characterKeys.Add(entry.Term.Substring(0,entry.Term.Length-"charName".Length));
                    if(!Terms.ContainsKey(display)||entry.Term.StartsWith("lang/",StringComparison.Ordinal))Terms[display]=entry.Term;
                }
                foreach(var entry in smartTerms)
                {
                    string resolved=ExpandSmart(entry.Pattern);
                    if(resolved!=entry.Pattern)Terms[resolved]="@smart/"+entry.Key;
                }
                foreach(string key in characterKeys)
                {
                    string full=CharacterName(key);
                    if(full.Length>0)Terms[full]="@hero/"+key;
                }
                string joins=JoinsText();
                if(joins.Length>0)Terms[joins]="@joins";
            }
            foreach(var group in Formats.Values)group.Sort((a,b)=>(b.Prefix.Length+b.Suffix.Length+b.Between.Length).CompareTo(a.Prefix.Length+a.Suffix.Length+a.Between.Length));
            _language=language;
        }
        return Terms.TryGetValue(value,out var result)?result:"";
    }
    private static string ExpandSmart(string value)
    {
        return System.Text.RegularExpressions.Regex.Replace(value,@"\{\[([A-Z_0-9]+)\]\}",match=>
        {
            string word=LocalizationManager.GetTranslation("lang/smart/"+match.Groups[1].Value)??"";
            return word.Length==0?match.Value:word;
        });
    }
    private static string CharacterName(string key)
    {
        if(!key.StartsWith("characterLang/{",StringComparison.Ordinal)||!key.EndsWith("}",StringComparison.Ordinal))return "";
        var parts=new List<string>(3);
        foreach(string field in new[]{"prefix","charName","surname"})
        {
            string? t=LocalizationManager.GetTranslation(key+field);
            if(!string.IsNullOrWhiteSpace(t))parts.Add(t.Trim());
        }
        return string.Join(" ",parts);
    }
    private static string JoinsText()=>(LocalizationManager.GetTranslation("lang/charFound_joins")??"").Replace("%0","").Trim();
    internal static string Render(string fallback,string term)
    {
        if(string.IsNullOrEmpty(term))return fallback;
        string key=Code+"|"+term;
        if(!Translated.TryGetValue(key,out var translated))
        {translated=term.StartsWith("@smart/",StringComparison.Ordinal)?ExpandSmart(LocalizationManager.GetTranslation(term.Substring(7))??""):term=="@level"?(LocalizationManager.GetTranslation("lang/ws_treasure_found_level")??"")+"%0":term=="@joins"?JoinsText():term.StartsWith("@hero/",StringComparison.Ordinal)?CharacterName(term.Substring(6)):LocalizationManager.GetTranslation(term)??"";Translated[key]=translated;}
        return translated.Length==0?fallback:translated;
    }
    internal static void Capture(HudElement element)
    {
        string value=element.Text;
        element.Term=TermFor(value);
        if(element.Term.Length!=0||string.IsNullOrEmpty(value)||value.Length>1024)return;
        if(!Captions.TryGetValue(value,out var caption))
        {
            if(!Match(value,value[0],out caption)&&!Match(value,'\0',out caption))MatchSentences(value,out caption);
            if(Captions.Count>=2048)Captions.Clear();
            Captions[value]=caption;
        }
        element.Term=caption.Term;element.Arg0=caption.A;element.Arg1=caption.B;
    }
    private static bool Match(string value,char initial,out (string Term,string A,string B) caption)
    {
        caption=("","","");
        if(!Formats.TryGetValue(initial,out var formats))return false;
        foreach(var f in formats)
        {
            if(value.Length<=f.Prefix.Length+f.Suffix.Length||!value.StartsWith(f.Prefix,StringComparison.Ordinal)||!value.EndsWith(f.Suffix,StringComparison.Ordinal))continue;
            string a=value.Substring(f.Prefix.Length,value.Length-f.Prefix.Length-f.Suffix.Length),b="";
            if(f.HasSecond)
            {
                int split=a.IndexOf(f.Between,StringComparison.Ordinal);
                if(split<=0||split+f.Between.Length>=a.Length)continue;
                b=a.Substring(split+f.Between.Length);a=a.Substring(0,split);
            }
            if(!EncodeArgument(ref a)||f.HasSecond&&!EncodeArgument(ref b))continue;
            caption=(f.Key,a,b);return true;
        }
        return false;
    }
    private static void MatchSentences(string text,out (string Term,string A,string B) caption)
    {
        caption=("","","");
        var parts=new List<string>();
        int start=0;
        for(int i=0;i<text.Length;i++)
        {
            if(i+1<text.Length&&".!?。！？".IndexOf(text[i])<0)continue;
            if(i+1<text.Length&&char.IsDigit(text[i+1])&&i>0&&char.IsDigit(text[i-1]))continue;
            string part=text.Substring(start,i-start+1);
            string value=part.TrimStart();
            if(value.Length==0||value.Contains('\u001f'))return;
            (string Term,string A,string B) match;
            if(Terms.TryGetValue(value,out var key))match=(key,"","");
            else if(!Match(value,value[0],out match)&&!Match(value,'\0',out match))return;
            parts.Add(part.Substring(0,part.Length-value.Length)+"\u001f"+match.Term+"\u001f"+match.A+"\u001f"+match.B);
            if(parts.Count>8)return;
            start=i+1;
        }
        if(parts.Count<2)return;
        string recipe=string.Join("\u001e",parts);
        if(recipe.Length<=1024)caption=("@sentences",recipe,"");
    }
    private static bool EncodeArgument(ref string value)
    {
        if(Terms.TryGetValue(value,out var key)){value="\u0001"+key;return true;}
        if(value.Length==0)return false;
        foreach(char c in value)if(!char.IsDigit(c)&&"+-.,% ".IndexOf(c)<0)return false;
        return true;
    }
    private static string Argument(string value)=>value.StartsWith("\u0001",StringComparison.Ordinal)?Render("",value.Substring(1)):value;
    internal static string Display(HudElement element)
    {
        if(element.Term=="@sentences")
        {
            var result=new System.Text.StringBuilder();
            foreach(var part in element.Arg0.Split('\u001e'))
            {
                string[] fields=part.Split('\u001f');
                if(fields.Length!=4)return element.Text;
                string sentence=Render("",fields[1]);
                if(sentence.Length==0)return element.Text;
                result.Append(fields[0]).Append(sentence.Replace("%0",Argument(fields[2])).Replace("%1",Argument(fields[3])));
            }
            return result.ToString();
        }
        string text=Render(element.Text,element.Term);
        if(element.Arg0.Length==0)return text;
        return text.Replace("%0",Argument(element.Arg0)).Replace("%1",Argument(element.Arg1));
    }
    private static readonly string[] OtherCodes={"fr","it","de","es","ja","ko","pl","pt","zh","tr","uk"};
    private static readonly (string Ru,string En,string[] Other)[] Phrases={
        ("Создайте игру или введите код хоста.","Host a game or enter the host’s code.","Hébergez une partie ou entrez le code de l’hôte.|Ospita una partita o inserisci il codice dell’host.|Spiel erstellen oder Host-Code eingeben.|Crea una partida o introduce el código del anfitrión.|ゲームを作成するかホストのコードを入力してください。|게임을 만들거나 호스트 코드를 입력하세요.|Utwórz grę lub wpisz kod gospodarza.|Crie uma partida ou digite o código do anfitrião.|创建游戏或输入房主的代码。|Oyun kurun veya ev sahibinin kodunu girin.|Створіть гру або введіть код хоста.".Split('|')),
        ("Кампания хоста загружена. Общий прогресс записывает хост.","Host campaign loaded. The host saves shared progress.","Campagne chargée. L’hôte sauvegarde la progression commune.|Campagna caricata. L’host salva i progressi condivisi.|Kampagne geladen. Der Host speichert den gemeinsamen Fortschritt.|Campaña cargada. El anfitrión guarda el progreso compartido.|キャンペーンを読み込みました。共有の進行状況はホストが保存します。|캠페인을 불러왔습니다. 호스트가 공동 진행 상황을 저장합니다.|Wczytano kampanię. Gospodarz zapisuje wspólne postępy.|Campanha carregada. O anfitrião salva o progresso compartilhado.|战役已载入。共享进度由房主保存。|Sefer yüklendi. Ortak ilerlemeyi ev sahibi kaydeder.|Кампанію завантажено. Спільний прогрес зберігає хост.".Split('|')),
        ("Выбор героя","Choose your hero","Choix du héros|Scegli un eroe|Helden wählen|Elige un héroe|キャラクター選択|영웅 선택|Wybierz bohatera|Escolha seu herói|选择英雄|Kahraman seç|Вибір героя".Split('|')),
        ("Подтвердить","Confirm","Confirmer|Conferma|Bestätigen|Confirmar|決定|확인|Potwierdź|Confirmar|确认|Onayla|Підтвердити".Split('|')),
        ("Своя игра","Your game","Votre partie|La tua partita|Eigenes Spiel|Tu partida|自分のゲーム|내 게임|Twoja gra|Sua partida|我的游戏|Kendi oyunun|Власна гра".Split('|')),
        ("Игра друга","Friend’s game","Partie d’un ami|Partita di un amico|Spiel eines Freundes|Partida de un amigo|フレンドのゲーム|친구의 게임|Gra znajomego|Partida de um amigo|好友的游戏|Arkadaşının oyunu|Гра друга".Split('|')),
        ("Ваша игра — ваш хост","Host your own game","Hébergez votre partie|Ospita la tua partita|Eigenes Spiel hosten|Aloja tu partida|自分でゲームをホスト|내 게임 호스팅|Utwórz własną grę|Hospede sua partida|主持自己的游戏|Kendi oyununu kur|Створіть власну гру".Split('|')),
        ("ЛОКАЛЬНАЯ СЕТЬ","LAN","Réseau local|Rete locale|Lokales Netzwerk|Red local|ローカルネットワーク|로컬 네트워크|Sieć lokalna|Rede local|局域网|Yerel ağ|Локальна мережа".Split('|')),
        ("Подключение по коду игры из Steam","Join with a Steam lobby code","Rejoindre avec un code Steam|Unisciti con un codice Steam|Mit Steam-Lobbycode beitreten|Únete con un código de Steam|Steamロビーコードで参加|Steam 로비 코드로 참가|Dołącz za pomocą kodu Steam|Entre com um código Steam|使用 Steam 大厅代码加入|Steam lobi koduyla katıl|Приєднання за кодом Steam".Split('|')),
        ("КОПИРОВАТЬ","COPY","COPIER|COPIA|KOPIEREN|COPIAR|コピー|복사|KOPIUJ|COPIAR|复制|KOPYALA|КОПІЮВАТИ".Split('|')),
        ("ВСТАВИТЬ","PASTE","COLLER|INCOLLA|EINFÜGEN|PEGAR|貼り付け|붙여넣기|WKLEJ|COLAR|粘贴|YAPIŞTIR|ВСТАВИТИ".Split('|')),
        ("СОЗДАТЬ ИГРУ","HOST GAME","CRÉER|CREA PARTITA|SPIEL ERSTELLEN|CREAR PARTIDA|ゲーム作成|게임 만들기|UTWÓRZ GRĘ|CRIAR PARTIDA|创建游戏|OYUN KUR|СТВОРИТИ ГРУ".Split('|')),
        ("ПОДКЛЮЧИТЬСЯ","JOIN","REJOINDRE|UNISCITI|BEITRETEN|UNIRSE|参加|참가|DOŁĄCZ|ENTRAR|加入|KATIL|ПРИЄДНАТИСЯ".Split('|')),
        ("ГЕРОЙ ГОСТЯ: ","GUEST HERO: ","HÉROS INVITÉ: |EROE OSPITE: |GASTHELD: |HÉROE INVITADO: |ゲストの英雄: |게스트 영웅: |BOHATER GOŚCIA: |HERÓI DO CONVIDADO: |客方英雄: |KONUK KAHRAMAN: |ГЕРОЙ ГОСТЯ: ".Split('|')),
        ("КАК У ХОСТА","SAME AS HOST","COMME L’HÔTE|COME L’HOST|WIE HOST|COMO EL ANFITRIÓN|ホストと同じ|호스트와 동일|JAK U GOSPODARZA|IGUAL AO ANFITRIÃO|与房主相同|EV SAHİBİYLE AYNI|ЯК У ХОСТА".Split('|')),
        ("НАЧАТЬ","START","COMMENCER|INIZIA|STARTEN|EMPEZAR|開始|시작|ROZPOCZNIJ|INICIAR|开始|BAŞLAT|ПОЧАТИ".Split('|')),
        ("ОТКЛЮЧИТЬСЯ","DISCONNECT","DÉCONNECTER|DISCONNETTI|TRENNEN|DESCONECTAR|切断|연결 해제|ROZŁĄCZ|DESCONECTAR|断开连接|BAĞLANTIYI KES|ВІД’ЄДНАТИСЯ".Split('|')),
        ("НАЗАД","BACK","RETOUR|INDIETRO|ZURÜCK|VOLVER|戻る|뒤로|WRÓĆ|VOLTAR|返回|GERİ|НАЗАД".Split('|')),
        ("Выберите героя перед подключением.","Choose your hero before joining.","Choisissez un héros avant de rejoindre.|Scegli un eroe prima di unirti.|Wähle vor dem Beitritt einen Helden.|Elige un héroe antes de unirte.|参加前に英雄を選んでください。|참가하기 전에 영웅을 선택하세요.|Wybierz bohatera przed dołączeniem.|Escolha o herói antes de entrar.|请先选择英雄再加入。|Katılmadan önce kahramanını seç.|Виберіть героя перед приєднанням.".Split('|')),
        ("В профиле пока нет других доступных героев.","This profile has no other heroes available.","Aucun autre héros disponible.|Nessun altro eroe disponibile.|Keine weiteren Helden verfügbar.|No hay otros héroes disponibles.|ほかに選べる英雄はいません。|선택할 다른 영웅이 없습니다.|Brak innych dostępnych bohaterów.|Nenhum outro herói disponível.|没有其他可用英雄。|Başka kahraman yok.|Інших доступних героїв немає.".Split('|')),
        ("Хост использует выбранного героя, если он открыт в его кампании и подходит к карте.","Your chosen hero must be available in the host campaign and on this map.","Le héros doit être disponible dans la campagne de l’hôte et sur cette carte.|L’eroe deve essere disponibile nella campagna dell’host e sulla mappa.|Der Held muss in der Host-Kampagne und auf dieser Karte verfügbar sein.|El héroe debe estar disponible en la campaña del anfitrión y en este mapa.|英雄はホストのキャンペーンとこのマップで使用可能である必要があります。|호스트 캠페인과 이 지도에서 사용 가능한 영웅이어야 합니다.|Bohater musi być dostępny w kampanii gospodarza i na tej mapie.|O herói precisa estar disponível na campanha do anfitrião e neste mapa.|英雄须在房主的战役及本地图中可用。|Kahraman ev sahibinin seferinde ve bu haritada kullanılabilmeli.|Герой має бути доступним у кампанії хоста й на цій мапі.".Split('|')),
        ("Сначала создайте игру или введите код.","Create a game or enter a code first.","Créez une partie ou entrez un code.|Crea una partita o inserisci un codice.|Erstelle ein Spiel oder gib einen Code ein.|Crea una partida o introduce un código.|ゲームを作成するかコードを入力してください。|게임을 만들거나 코드를 입력하세요.|Utwórz grę lub podaj kod.|Crie uma partida ou digite um código.|请先创建游戏或输入代码。|Önce oyun kur veya kod gir.|Спочатку створіть гру або введіть код.".Split('|')),
        ("Код скопирован. Отправьте его другу.","Code copied. Send it to your friend.","Code copié. Envoyez-le à votre ami.|Codice copiato. Invialo al tuo amico.|Code kopiert. Schick ihn deinem Freund.|Código copiado. Envíalo a tu amigo.|コードをコピーしました。フレンドに送ってください。|코드를 복사했습니다. 친구에게 보내세요.|Skopiowano kod. Wyślij go znajomemu.|Código copiado. Envie ao seu amigo.|代码已复制，请发给好友。|Kod kopyalandı. Arkadaşına gönder.|Код скопійовано. Надішліть його другу.".Split('|')),
        ("Буфер обмена пуст.","Clipboard is empty.","Presse-papiers vide.|Appunti vuoti.|Zwischenablage leer.|Portapapeles vacío.|クリップボードは空です。|클립보드가 비어 있습니다.|Schowek jest pusty.|Área de transferência vazia.|剪贴板为空。|Pano boş.|Буфер обміну порожній.".Split('|')),
        ("Код или адрес слишком длинный.","Code or address is too long.","Code ou adresse trop long.|Codice o indirizzo troppo lungo.|Code oder Adresse zu lang.|Código o dirección demasiado largos.|コードまたはアドレスが長すぎます。|코드 또는 주소가 너무 깁니다.|Kod lub adres jest za długi.|Código ou endereço muito longo.|代码或地址过长。|Kod veya adres çok uzun.|Код або адреса задовгі.".Split('|')),
        ("Скопируйте числовой код лобби Steam без другого текста.","Copy only the numeric Steam lobby code.","Copiez uniquement le code numérique Steam.|Copia solo il codice numerico Steam.|Nur den numerischen Steam-Code kopieren.|Copia solo el código numérico de Steam.|Steamの数字コードだけをコピーしてください。|숫자로 된 Steam 코드만 복사하세요.|Skopiuj tylko cyfry kodu Steam.|Copie apenas o código numérico do Steam.|请只复制 Steam 数字代码。|Yalnızca sayısal Steam kodunu kopyala.|Скопіюйте лише цифровий код Steam.".Split('|')),
        ("Код вставлен. Нажмите «Подключиться».","Code pasted. Select Join.","Code collé. Sélectionnez Rejoindre.|Codice incollato. Seleziona Unisciti.|Code eingefügt. Wähle Beitreten.|Código pegado. Selecciona Unirse.|コードを貼り付けました。「参加」を選んでください。|코드를 붙여넣었습니다. 참가를 선택하세요.|Wklejono kod. Wybierz Dołącz.|Código colado. Selecione Entrar.|代码已粘贴。请选择加入。|Kod yapıştırıldı. Katıl’a bas.|Код вставлено. Виберіть «Приєднатися».".Split('|')),
        ("Адрес хоста и порт, например 192.168.1.10:7777","Host address and port, e.g. 192.168.1.10:7777","Adresse et port, ex. 192.168.1.10:7777|Indirizzo e porta, es. 192.168.1.10:7777|Hostadresse und Port, z. B. 192.168.1.10:7777|Dirección y puerto, p. ej. 192.168.1.10:7777|ホストのアドレスとポート（例 192.168.1.10:7777）|호스트 주소와 포트 예: 192.168.1.10:7777|Adres i port, np. 192.168.1.10:7777|Endereço e porta, ex. 192.168.1.10:7777|房主地址及端口，例如 192.168.1.10:7777|Adres ve port, ör. 192.168.1.10:7777|Адреса й порт хоста, наприклад 192.168.1.10:7777".Split('|')),
        ("Код игры","Lobby code","Code du salon|Codice lobby|Lobbycode|Código de sala|ロビーコード|로비 코드|Kod lobby|Código da sala|大厅代码|Lobi kodu|Код лобі".Split('|')),
        ("IP-адрес","IP address","Adresse IP|Indirizzo IP|IP-Adresse|Dirección IP|IPアドレス|IP 주소|Adres IP|Endereço IP|IP 地址|IP adresi|IP-адреса".Split('|')),
        ("Введите код игры, полученный от хоста.","Enter the code from the host.","Entrez le code de l’hôte.|Inserisci il codice dell’host.|Gib den Code des Hosts ein.|Introduce el código del anfitrión.|ホストのコードを入力してください。|호스트 코드를 입력하세요.|Wpisz kod gospodarza.|Digite o código do anfitrião.|请输入房主代码。|Ev sahibinin kodunu gir.|Введіть код хоста.".Split('|')),
        ("Введите адрес в формате IP:порт.","Enter the address as IP:port.","Entrez IP:port.|Inserisci IP:porta.|IP:Port eingeben.|Introduce IP:puerto.|IP:ポートを入力してください。|IP:포트를 입력하세요.|Wpisz IP:port.|Digite IP:porta.|请输入 IP:端口。|IP:port gir.|Введіть IP:порт.".Split('|')),
        ("Создайте игру или подключитесь к хосту.","Host a game or join a host.","Créez ou rejoignez une partie.|Crea una partita o unisciti a un host.|Erstelle ein Spiel oder tritt bei.|Crea una partida o únete a otra.|ゲームを作成するか参加してください。|게임을 만들거나 참가하세요.|Utwórz grę lub dołącz do gospodarza.|Crie uma partida ou entre em outra.|创建或加入游戏。|Oyun kur veya oyuna katıl.|Створіть гру або приєднайтеся до хоста.".Split('|')),
        ("Игра создана. Порт ","Game created. Port ","Partie créée. Port |Partita creata. Porta |Spiel erstellt. Port |Partida creada. Puerto |ゲーム作成。ポート |게임 생성됨. 포트 |Utworzono grę. Port |Partida criada. Porta |游戏已创建。端口 |Oyun kuruldu. Port |Гру створено. Порт ".Split('|')),
        ("Игра создана. Код: ","Game created. Code: ","Partie créée. Code: |Partita creata. Codice: |Spiel erstellt. Code: |Partida creada. Código: |ゲーム作成。コード: |게임 생성됨. 코드: |Utworzono grę. Kod: |Partida criada. Código: |游戏已创建。代码: |Oyun kuruldu. Kod: |Гру створено. Код: ".Split('|')),
        ("Ожидание игроков: ","Waiting for players: ","Joueurs en attente: |In attesa dei giocatori: |Warten auf Spieler: |Esperando jugadores: |参加待ち: |플레이어 대기 중: |Oczekiwanie na graczy: |Aguardando jogadores: |等待玩家: |Oyuncular bekleniyor: |Очікування гравців: ".Split('|')),
        ("Подключение к хосту…","Connecting to host…","Connexion à l’hôte…|Connessione all’host…|Verbindung zum Host…|Conectando al anfitrión…|ホストに接続中…|호스트에 연결 중…|Łączenie z gospodarzem…|Conectando ao anfitrião…|正在连接房主…|Ev sahibine bağlanılıyor…|Підключення до хоста…".Split('|')),
        ("Сервер остановлен: ","Server stopped: ","Serveur arrêté: |Server arrestato: |Server gestoppt: |Servidor detenido: |サーバー停止: |서버 중지: |Serwer zatrzymany: |Servidor parado: |服务器已停止: |Sunucu durdu: |Сервер зупинено: ".Split('|')),
        ("Несовместимая версия мода","Incompatible mod version","Version du mod incompatible|Versione mod incompatibile|Inkompatible Mod-Version|Versión del mod incompatible|MODのバージョンが一致しません|모드 버전 불일치|Niezgodna wersja moda|Versão do mod incompatível|模组版本不兼容|Mod sürümü uyumsuz|Несумісна версія мода".Split('|')),
        ("Подключение установлено. Ожидание забега хоста.","Connected. Waiting for the host to start.","Connecté. En attente de l’hôte.|Connesso. In attesa dell’host.|Verbunden. Warten auf den Host.|Conectado. Esperando al anfitrión.|接続しました。開始を待っています。|연결됨. 호스트를 기다리는 중입니다.|Połączono. Oczekiwanie na start.|Conectado. Aguardando o anfitrião.|已连接，等待房主开始。|Bağlandı. Ev sahibi bekleniyor.|З’єднано. Очікування початку забігу.".Split('|')),
        ("Игрок подключился. Участников: ","Player joined. Players: ","Joueur connecté. Participants: |Giocatore connesso. Giocatori: |Spieler beigetreten. Spieler: |Se unió un jugador. Jugadores: |プレイヤー参加。人数: |플레이어 참가. 인원: |Gracz dołączył. Gracze: |Jogador entrou. Jogadores: |玩家已加入。人数: |Oyuncu katıldı. Oyuncular: |Гравець приєднався. Учасники: ".Split('|')),
        ("Игрок отключился. Участников: ","Player left. Players: ","Joueur parti. Participants: |Giocatore uscito. Giocatori: |Spieler verlassen. Spieler: |Salió un jugador. Jugadores: |プレイヤー退出。人数: |플레이어 퇴장. 인원: |Gracz wyszedł. Gracze: |Jogador saiu. Jogadores: |玩家已离开。人数: |Oyuncu ayrıldı. Oyuncular: |Гравець вийшов. Учасники: ".Split('|')),
        ("Подключение закрыто: ","Connection closed: ","Connexion fermée: |Connessione chiusa: |Verbindung geschlossen: |Conexión cerrada: |接続終了: |연결 종료: |Połączenie zamknięte: |Conexão encerrada: |连接已关闭: |Bağlantı kapandı: |З’єднання закрито: ".Split('|')),
        ("Хост не ответил за 10 секунд.","Host timed out after 10 seconds.","L’hôte n’a pas répondu en 10 s.|Nessuna risposta dall’host entro 10 s.|Keine Host-Antwort nach 10 s.|El anfitrión no respondió en 10 s.|ホストが10秒間応答しませんでした。|10초 동안 호스트 응답이 없습니다.|Brak odpowiedzi gospodarza przez 10 s.|O anfitrião não respondeu em 10 s.|房主 10 秒内无响应。|Ev sahibi 10 saniyede yanıt vermedi.|Хост не відповів за 10 секунд.".Split('|')),
        ("Хост отключился.","Host disconnected.","Hôte déconnecté.|Host disconnesso.|Host getrennt.|Anfitrión desconectado.|ホストが切断しました。|호스트 연결이 끊겼습니다.|Gospodarz rozłączył się.|Anfitrião desconectado.|房主已断开。|Ev sahibi ayrıldı.|Хост від’єднався.".Split('|')),
        ("Не удалось подключиться: ","Connection failed: ","Échec de connexion: |Connessione fallita: |Verbindung fehlgeschlagen: |Error de conexión: |接続失敗: |연결 실패: |Błąd połączenia: |Falha de conexão: |连接失败: |Bağlantı başarısız: |Помилка підключення: ".Split('|')),
        ("Войдите в Steam и запустите игру из своей библиотеки.","Sign in to Steam and launch the game from your library.","Connectez-vous à Steam et lancez le jeu depuis votre bibliothèque.|Accedi a Steam e avvia il gioco dalla libreria.|Bei Steam anmelden und aus der Bibliothek starten.|Inicia sesión en Steam y abre el juego desde tu biblioteca.|Steamにログインし、ライブラリから起動してください。|Steam 로그인 후 라이브러리에서 실행하세요.|Zaloguj się do Steam i uruchom grę z biblioteki.|Entre no Steam e abra o jogo pela biblioteca.|请登录 Steam 并从库中启动游戏。|Steam’e girip oyunu kütüphaneden başlat.|Увійдіть у Steam і запустіть гру з бібліотеки.".Split('|')),
        ("Steam запущен в контексте другого приложения: ","Steam is running with another app ID: ","Steam utilise un autre ID: |Steam usa un altro ID: |Steam nutzt eine andere App-ID: |Steam usa otro ID: |SteamのアプリIDが異なります: |Steam 앱 ID 불일치: |Inny identyfikator aplikacji Steam: |Steam usa outro ID: |Steam 应用 ID 不符: |Steam uygulama kimliği farklı: |Steam використовує інший ID: ".Split('|')),
        ("Для этого режима нужен Warhammer Survivors в Steam.","This mode requires Warhammer Survivors on Steam.","Ce mode nécessite Warhammer Survivors sur Steam.|Serve Warhammer Survivors su Steam.|Warhammer Survivors auf Steam erforderlich.|Se requiere Warhammer Survivors en Steam.|Steam版Warhammer Survivorsが必要です。|Steam판 Warhammer Survivors가 필요합니다.|Wymagana gra Warhammer Survivors na Steam.|Requer Warhammer Survivors no Steam.|需要 Steam 版 Warhammer Survivors。|Steam’de Warhammer Survivors gerekli.|Потрібна Warhammer Survivors у Steam.".Split('|')),
        ("Создание игры через Steam…","Creating Steam lobby…","Création du salon Steam…|Creazione lobby Steam…|Steam-Lobby wird erstellt…|Creando sala de Steam…|Steamロビーを作成中…|Steam 로비 생성 중…|Tworzenie lobby Steam…|Criando sala Steam…|正在创建 Steam 大厅…|Steam lobisi kuruluyor…|Створення лобі Steam…".Split('|')),
        ("Подключение к игре через Steam…","Joining Steam lobby…","Connexion au salon Steam…|Accesso alla lobby Steam…|Steam-Lobby wird betreten…|Entrando en la sala de Steam…|Steamロビーに参加中…|Steam 로비 참가 중…|Dołączanie do lobby Steam…|Entrando na sala Steam…|正在加入 Steam 大厅…|Steam lobisine katılınıyor…|Приєднання до лобі Steam…".Split('|')),
        ("Steam не ответил за 20 секунд.","Steam timed out after 20 seconds.","Steam n’a pas répondu en 20 s.|Steam non ha risposto entro 20 s.|Keine Steam-Antwort nach 20 s.|Steam no respondió en 20 s.|Steamが20秒間応答しませんでした。|20초 동안 Steam 응답이 없습니다.|Brak odpowiedzi Steam przez 20 s.|Steam não respondeu em 20 s.|Steam 20 秒内无响应。|Steam 20 saniyede yanıt vermedi.|Steam не відповів за 20 секунд.".Split('|')),
        ("Хост закрыл игру. Соединение завершено.","The host closed the game. Disconnected.","L’hôte a fermé la partie.|L’host ha chiuso la partita.|Host hat das Spiel geschlossen.|El anfitrión cerró la partida.|ホストがゲームを終了しました。|호스트가 게임을 종료했습니다.|Gospodarz zamknął grę.|O anfitrião fechou a partida.|房主已关闭游戏。|Ev sahibi oyunu kapattı.|Хост закрив гру.".Split('|')),
        ("Нет P2P-соединения с хостом. Проверьте одинаковую версию мода или попробуйте локальную сеть.","No P2P connection to host. Check the mod version or try LAN.","Connexion P2P impossible. Vérifiez la version du mod ou essayez le réseau local.|Connessione P2P fallita. Verifica la versione del mod o prova la LAN.|P2P-Verbindung fehlgeschlagen. Mod-Version prüfen oder LAN versuchen.|Falló la conexión P2P. Comprueba la versión del mod o prueba la red local.|P2P接続に失敗しました。MODのバージョンを確認するかLANをお試しください。|P2P 연결 실패. 모드 버전을 확인하거나 LAN을 사용하세요.|Brak połączenia P2P. Sprawdź wersję moda lub użyj LAN.|Falha na conexão P2P. Verifique a versão do mod ou tente a rede local.|P2P 连接失败。请检查模组版本或尝试局域网。|P2P bağlantısı başarısız. Mod sürümünü kontrol et veya yerel ağı dene.|Немає P2P-з’єднання. Перевірте версію мода або спробуйте локальну мережу.".Split('|')),
        ("Игрок покинул лобби.","Player left the lobby.","Un joueur a quitté le salon.|Un giocatore ha lasciato la lobby.|Spieler hat die Lobby verlassen.|Un jugador salió de la sala.|プレイヤーがロビーを退出しました。|플레이어가 로비를 떠났습니다.|Gracz opuścił lobby.|Um jogador saiu da sala.|玩家已离开大厅。|Oyuncu lobiden ayrıldı.|Гравець залишив лобі.".Split('|')),
        ("Недопустимый размер сетевого пакета.","Invalid packet size.","Taille de paquet invalide.|Dimensione pacchetto non valida.|Ungültige Paketgröße.|Tamaño de paquete no válido.|パケットサイズが無効です。|패킷 크기가 잘못되었습니다.|Nieprawidłowy rozmiar pakietu.|Tamanho de pacote inválido.|数据包大小无效。|Geçersiz paket boyutu.|Некоректний розмір пакета.".Split('|')),
        ("Соединение с хостом установлено. Ожидание забега хоста.","Connected. Waiting for the host to start.","Connecté. En attente de l’hôte.|Connesso. In attesa dell’host.|Verbunden. Warten auf den Host.|Conectado. Esperando al anfitrión.|接続しました。開始を待っています。|연결됨. 호스트를 기다리는 중입니다.|Połączono. Oczekiwanie na start.|Conectado. Aguardando o anfitrião.|已连接，等待房主开始。|Bağlandı. Ev sahibi bekleniyor.|З’єднано. Очікування початку забігу.".Split('|')),
        ("Игрок подключился через Steam. Участников: ","Player joined through Steam. Players: ","Joueur connecté. Participants: |Giocatore connesso. Giocatori: |Spieler beigetreten. Spieler: |Se unió un jugador. Jugadores: |プレイヤー参加。人数: |플레이어 참가. 인원: |Gracz dołączył. Gracze: |Jogador entrou. Jogadores: |玩家已加入。人数: |Oyuncu katıldı. Oyuncular: |Гравець приєднався. Учасники: ".Split('|')),
        ("Steam не создал лобби: ","Steam could not create the lobby: ","Steam n’a pas créé le salon: |Steam non ha creato la lobby: |Steam-Lobby konnte nicht erstellt werden: |Steam no pudo crear la sala: |Steamロビーを作成できません: |Steam 로비 생성 실패: |Nie udało się utworzyć lobby Steam: |Falha ao criar sala Steam: |无法创建 Steam 大厅: |Steam lobisi kurulamadı: |Steam не створив лобі: ".Split('|')),
        ("Ошибка Steam: ","Steam error: ","Erreur Steam: |Errore Steam: |Steam-Fehler: |Error de Steam: |Steamエラー: |Steam 오류: |Błąd Steam: |Erro Steam: |Steam 错误: |Steam hatası: |Помилка Steam: ".Split('|')),
        ("Steam не разрешил вход: ","Steam refused entry: ","Accès Steam refusé: |Accesso Steam negato: |Steam-Beitritt verweigert: |Steam denegó el acceso: |Steamが参加を拒否しました: |Steam 참가 거부: |Steam odmówił dostępu: |Steam recusou a entrada: |Steam 拒绝加入: |Steam erişimi reddetti: |Steam відхилив вхід: ".Split('|')),
        ("У хоста другая версия мода.","Host has a different mod version.","La version du mod de l’hôte diffère.|La versione del mod dell’host è diversa.|Host hat eine andere Mod-Version.|El anfitrión tiene otra versión del mod.|ホストとMODのバージョンが違います。|호스트의 모드 버전이 다릅니다.|Gospodarz ma inną wersję moda.|A versão do mod do anfitrião é diferente.|房主使用了其他模组版本。|Ev sahibinin mod sürümü farklı.|У хоста інша версія мода.".Split('|')),
        ("Лобби найдено. Устанавливается соединение с хостом…","Lobby found. Connecting to host…","Salon trouvé. Connexion à l’hôte…|Lobby trovata. Connessione all’host…|Lobby gefunden. Verbindung zum Host…|Sala encontrada. Conectando…|ロビー発見。接続中…|로비 발견. 호스트에 연결 중…|Znaleziono lobby. Łączenie…|Sala encontrada. Conectando…|已找到大厅，正在连接…|Lobi bulundu. Bağlanılıyor…|Лобі знайдено. Підключення…".Split('|')),
    };
    internal static string Menu(string text)
    {
        if(string.IsNullOrEmpty(text)||Code.StartsWith("ru",StringComparison.OrdinalIgnoreCase))return text;
        int locale=Array.FindIndex(OtherCodes,code=>Code.StartsWith(code,StringComparison.OrdinalIgnoreCase));
        foreach(var pair in Phrases)
            if(text.Contains(pair.Ru,StringComparison.Ordinal))
                text=text.Replace(pair.Ru,locale<0?pair.En:pair.Other[locale]);
        return text;
    }
}

