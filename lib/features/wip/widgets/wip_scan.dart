import 'package:flutter/material.dart';

import 'package:asset360_mobile/app/theme/app_text.dart';
import 'package:asset360_mobile/core/widgets/widgets.dart';

/// Camera / QR / barcode scan through the app's shared scanner screen (it also offers typing the code and
/// demo-code chips). Returns the code, or null when cancelled.
Future<String?> wipScan(BuildContext context, {required String title, List<String> suggestions = const []}) =>
    showScanCapture(context, title: title, suggestions: suggestions);

/// Small dialog to type an ID by hand. Returns the trimmed text or null.
Future<String?> wipEnterManually(BuildContext context, {required String title, required String hint}) {
  final c = TextEditingController();
  return showDialog<String>(
    context: context,
    useRootNavigator: false,
    builder: (dialog) => AlertDialog(
      title: Text(title),
      content: TextField(
        key: const ValueKey('wip-manual-field'),
        controller: c,
        autofocus: true,
        textInputAction: TextInputAction.done,
        decoration: InputDecoration(hintText: hint),
        onSubmitted: (v) => Navigator.pop(dialog, v.trim()),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.pop(dialog),
          child: Text('Cancel', style: AppText.link),
        ),
        FilledButton(
          key: const ValueKey('wip-manual-ok'),
          onPressed: () => Navigator.pop(dialog, c.text.trim()),
          child: const Text('Find'),
        ),
      ],
    ),
  ).whenComplete(() => Future<void>.delayed(const Duration(milliseconds: 300), c.dispose));
}
