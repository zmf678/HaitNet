"""Execute the exported action graphs against local fixtures. No real network or account."""
from pathlib import Path
import plistlib
import re
import sys
from urllib.parse import parse_qs, quote, urlparse

FOLDER = Path(sys.argv[1])
IP = "192.0.2.32"
WIFI = "HAIT-Student-5G-13"
PORTAL = "http://211.69.15.10:6060"
RULES = "http://211.69.15.36:8080/ext/check-password/complexity"
PROBE = "http://www.msftconnecttest.com/connecttest.txt"
PASSWORD = "Demo+&?#=测%!"
USER = "sample_123"
cases = 0


def run(*, portal=False, choice=0, ip=IP, wifi=WIFI, name=USER, password=PASSWORD,
        changed_ip=0, changed_wifi=0, form_changes=None, config_changes=None,
        data_changes=None, rules_passed=True, reply="0", cancel=False, probe_ok=True):
    global cases
    cases += 1
    base = 'HaitNet-Portal' if portal else 'HaitNet-Login'
    document = plistlib.loads((FOLDER / (base + '.plist')).read_bytes())
    actions = document['WFWorkflowActions']
    values, active, events = {}, [True], []
    picked, last, reads, names = '', None, 0, 0
    form = {'wlanuserip': IP, 'wlanacname': 'HAIT-SR8808', **(form_changes or {})}
    config = {'listpasscode': '0', 'checkOnlineFlag': 0, 'id': 11,
              'timestamp': 1823456789123, 'uuid': 'mock-uuid', **(config_changes or {})}
    init = {'portalForm': form, 'portalconfig': config, 'authByRas': False, 'dropMacAuth': False,
            'serverForm': {'serverip': '192.0.2.3', 'portalVer': 1}, **(data_changes or {})}
    landing = PORTAL + '/portalReceiveAction.do?wlanuserip=' + ip + '&wlanacname=HAIT-SR8808'

    def value(obj):
        if not isinstance(obj, dict):
            return obj
        if obj.get('Type') == 'Variable':
            return value(obj['Variable'])
        if obj.get('Type') == 'ActionOutput':
            return values[obj['OutputUUID']]
        inner = obj['Value']
        if obj.get('WFSerializationType') == 'WFTextTokenString':
            text = inner['string']
            for location, token in inner.get('attachmentsByRange', {}).items():
                index = int(location[1:].split(',')[0])
                assert text[index] == '\ufffc'
            tokens = inner.get('attachmentsByRange', {})
            return ''.join(str(value(tokens['{%d, 1}' % index])) if char == '\ufffc' else char
                           for index, char in enumerate(text))
        if isinstance(inner, dict) and 'WFDictionaryFieldValueItems' in inner:
            return {value(i['WFKey']): value(i['WFValue']) for i in inner['WFDictionaryFieldValueItems']}
        return value(inner)

    def request(p):
        url = value(p['WFURL'])
        parsed = urlparse(url)
        if url == PROBE:
            assert events == []
            events.append('probe')
            return 'Microsoft Connect Test' if probe_ok else '<html>redirect</html>'
        assert value(p['WFHTTPHeaders']) == {'Referer': landing}
        if url == RULES:
            assert p['WFHTTPMethod'] == 'POST' and p['WFHTTPBodyType'] == 'JSON'
            body = value(p['WFJSONValues'])
            assert body['password'] == password and body['userId'] == USER + suffix
            assert body['requireDigit'] is False and body['minLength'] == '8'
            events.append('rules')
            return {'result': 1, 'data': {'passed': rules_passed}}
        assert url.startswith(PORTAL + '/') and p['WFHTTPMethod'] == 'GET'
        query = parse_qs(parsed.query, keep_blank_values=True, strict_parsing=True)
        assert query['wlanuserip'] == [IP] and query['wlanacname'] == ['HAIT-SR8808']
        if parsed.path == '/PortalJsonAction.do':
            assert query == {'wlanuserip': [IP], 'wlanacname': ['HAIT-SR8808'], 'viewStatus': ['1']}
            events.append('session')
            return init
        assert parsed.path == '/quickauth.do' and events[-1] == 'rules'
        assert query['passwd'] == [password] and query['userid'] == [USER + suffix]
        for key in ['ssid', 'vlan', 'mac']:
            assert query[key] == [form.get(key, '')]
        assert query['uuid'] == ['mock-uuid'] and query['timestamp'] == ['1823456789123']
        assert query['portaltype'] == [init.get('portaltypeDefaultVal', '')]
        events.append('submit')
        return {'code': reply} if reply is not None else {}

    suffix = ['@gxylocal', '@gxyyd', '@gxylt', '@gxydx', '', ''][choice]
    for item in actions:
        action = item['WFWorkflowActionIdentifier'].removeprefix('is.workflow.actions.')
        p = item.get('WFWorkflowActionParameters', {})
        mode = p.get('WFControlFlowMode')
        if action in ('conditional', 'choosefrommenu'):
            if mode == 0:
                if not active[-1]:
                    active.append(False)
                elif action == 'choosefrommenu':
                    picked = p['WFMenuItems'][choice]
                    active.append(False)
                else:
                    x = value(p['WFInput'])
                    y = value(p.get('WFConditionalActionString'))
                    active.append({100: bool(x), 101: not x, 4: x == y, 5: x != y}[p['WFCondition']])
            elif mode == 1:
                active[-1] = active[-2] and (p['WFMenuItemTitle'] == picked if action == 'choosefrommenu' else not active[-1])
            else:
                active.pop()
                if 'UUID' in p and active[-1]:
                    values[p['UUID']] = last
            continue
        if not active[-1]:
            continue
        if action == 'exit':
            break
        if action in ('comment', 'nothing'):
            last = None
        elif action == 'getipaddress':
            assert p['WFIPAddressSourceOption'] == 'Local'
            reads += 1
            last = '192.0.2.99' if changed_ip == reads else ip
        elif action == 'getwifi':
            assert p['WFWiFiDetail'] == 'Network Name'
            names += 1
            last = 'Personal Hotspot' if changed_wifi == names else wifi
        elif action == 'text.match':
            last = bool(re.search(p['WFMatchTextPattern'], value(p['WFInput'])))
        elif action == 'text.trimwhitespace':
            last = value(p['WFInput']).strip()
        elif action == 'gettext':
            last = value(p['WFTextActionText'])
        elif action in ('detect.dictionary', 'detect.text'):
            last = value(p['WFInput'])
        elif action == 'getvalueforkey':
            last = value(p['WFInput']).get(p['WFDictionaryKey'], '')
        elif action == 'urlencode':
            last = quote(value(p['WFInput']), safe='')
        elif action == 'downloadurl':
            last = request(p)
        elif action == 'ask':
            assert not p.get('WFAskActionDefaultAnswer')
            events.append(p['CustomOutputName'])
            if cancel and events[-1] == 'password':
                break
            last = name if p['CustomOutputName'] == 'account' else password
        elif action == 'alert':
            assert PASSWORD not in value(p['WFAlertActionMessage'])
            if cancel and p['WFAlertActionCancelButtonShown']:
                break
            events.append(p['WFAlertActionTitle'])
        elif action == 'openurl':
            assert value(p['WFInput']) == landing
            events.append('browser')
        else:
            raise AssertionError(action)
        if 'UUID' in p:
            values[p['UUID']] = last
    return events


for index in range(4):
    assert run(choice=index) == ['session', 'account', 'password', 'rules', 'submit', '校园网认证成功']
assert run(form_changes={'ssid': WIFI, 'vlan': '23', 'mac': 'demo:01'}, data_changes={'portaltypeDefaultVal': 'abc'})[-1] == '校园网认证成功'
for invalid in ('', 'HAIT-Student-5G-13-other', 'Other', 'HAIT-Teacher'):
    assert run(wifi=invalid) == ['未识别到学生网']
for invalid in ('', '0.0.0.0', '127.0.0.1', '169.254.1.2', 'fe80::1'):
    assert run(ip=invalid) == ['未取得可用地址']
for params in ({'form_changes': {'wlanuserip': '192.0.2.200'}}, {'form_changes': {'wlanacname': 'foreign'}},
               {'data_changes': {'serverForm': {}}}, {'data_changes': {'portalForm': {}}},
               {'data_changes': {'portalconfig': {}}}, {'config_changes': {'uuid': ''}},
               {'config_changes': {'listpasscode': '1'}}, {'config_changes': {'checkOnlineFlag': 1}},
               {'data_changes': {'authByRas': True}}, {'data_changes': {'dropMacAuth': True}}):
    assert 'account' not in run(**params)
for params in ({'cancel': True}, {'name': 'bad@acct'}, {'password': ''}, {'password': 'a b'},
               {'changed_ip': 2}, {'changed_wifi': 2}):
    assert 'rules' not in run(**params)
for params in ({'rules_passed': False}, {'changed_ip': 3}, {'changed_wifi': 3}):
    result = run(**params)
    assert 'rules' in result and 'submit' not in result
for code in ('4', None, 'unknown'):
    result = run(reply=code)
    assert result.count('submit') == 1 and result[-1] == '请检查连接'
assert run(choice=4) == ['probe', '检测通过']
assert run(choice=4, probe_ok=False) == ['probe', '未确认联网']
assert run(choice=5) == ['browser']
assert run(portal=True)[-1] == 'browser'
assert run(portal=True, cancel=True) == []
assert 'browser' not in run(portal=True, changed_ip=2)
assert 'browser' not in run(portal=True, ip='169.254.1.2')
print(f'{cases} offline workflow cases passed')
