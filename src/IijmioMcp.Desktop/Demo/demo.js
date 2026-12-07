const screen = document.querySelector('#screen');
const scenario = new URLSearchParams(location.search).get('scenario');
const balance = '<h1>データ残量照会</h1><table><tr><th>総残量</th><td>7.25 GB</td></tr></table>';
const sharedBalance = '<h1>データ残量照会</h1>' +
    '<section><div>hdg00001 （模擬グループ）</div><div><span>総残量</span><span>21.22GB</span></div></section>' +
    '<section><div>hdc00001 データシェア中</div><div><span>総残量</span><span>0.01GB</span></div></section>' +
    '<section><div>hdc00002 データシェア中</div><div><span>総残量</span><span>0.01GB</span></div></section>';

function showCoupon(next) {
    screen.innerHTML = '<section role="dialog"><h1>mio優待券のお知らせ</h1>' +
        '<button type="button">閉じる</button></section>';
    document.cookie = 'demo_notice=; Path=/; Secure; SameSite=Strict; Max-Age=0';
    screen.querySelector('button').addEventListener('click', () => {
        document.cookie = 'demo_notice=closed; Path=/; Secure; SameSite=Strict';
        if (document.cookie.split('; ').includes('demo_notice=closed')) next();
    });
}

switch (scenario) {
    case 'balance':
        screen.innerHTML = balance;
        break;
    case 'shared':
        screen.innerHTML = sharedBalance;
        break;
    case 'notice':
        showCoupon(() => { screen.innerHTML = balance; });
        break;
    case 'notice_chain':
        showCoupon(() => {
            screen.innerHTML = '<h1>サービス照会</h1><p>ご契約中のサービスについて</p>' +
                '<button type="button" data-demo-balance>データ残量照会</button>';
            screen.querySelector('[data-demo-balance]').addEventListener('click', () => {
                screen.innerHTML = sharedBalance;
            });
        });
        break;
    case 'maintenance':
        screen.innerHTML = '<h1>メンテナンス中</h1><p>ただいま残量照会を停止しています。</p>';
        break;
    case 'additional_auth':
        screen.innerHTML = '<h1>二段階認証</h1><p>実際には認証コードの入力が必要な画面です。</p>';
        break;
    case 'login_rejected':
        screen.innerHTML = '<h1>ログイン</h1><p role="alert">ID またはパスワードが正しくありません。</p>';
        break;
    case 'ambiguous':
        screen.innerHTML = '<h1>データ残量照会</h1><h2>回線 A</h2><dl><dt>総残量</dt><dd>7.25 GB</dd></dl>' +
            '<h2>シェアグループ B</h2><dl><dt>総残量</dt><dd>4.50 GB</dd></dl>';
        break;
    case 'overlay':
        screen.innerHTML = balance + '<dialog><h1>ご案内</h1><p>内容を確認してください。</p></dialog>';
        screen.querySelector('dialog').showModal();
        break;
    default:
        screen.innerHTML = '<h1>サンプル</h1><p>既知の画面に該当しないサンプルです。</p>';
}
