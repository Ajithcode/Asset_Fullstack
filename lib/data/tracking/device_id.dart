/// The ONE way a device / gateway / repeater / tag id is compared or used as a map key (docs/api/MOBILE-API-CHANGES.md
/// section 10 #6): lower case, with `:` and `-` removed. The server shows an id as registered (`AB12CD34EF56` or
/// `ab12cd34ef56`) and matches it case-insensitively, so the app never compares ids as received. Display text stays as received.
String normaliseDeviceId(String? s) => s == null ? '' : s.trim().toLowerCase().replaceAll(':', '').replaceAll('-', '');

/// Same id, whatever the case / separators (empty ids never match).
bool sameDeviceId(String? a, String? b) {
  final k = normaliseDeviceId(a);
  return k.isNotEmpty && k == normaliseDeviceId(b);
}
