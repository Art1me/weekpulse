import 'package:flutter_test/flutter_test.dart';
import 'package:weekpulse_mobile/models/entities.dart';
import 'package:weekpulse_mobile/services/recurrence_service.dart';

void main() {
  group('RecurrenceService', () {
    test('week parity alternates weekly around anchor monday', () {
      final anchor = DateTime(2026, 12, 14);
      expect(RecurrenceService.getWeekParity(DateTime(2026, 12, 14), anchor, true), 'even');
      expect(RecurrenceService.getWeekParity(DateTime(2026, 12, 20), anchor, true), 'even');
      expect(RecurrenceService.getWeekParity(DateTime(2026, 12, 21), anchor, true), 'odd');
      expect(RecurrenceService.getWeekParity(DateTime(2026, 12, 7), anchor, true), 'odd');
    });

    test('classAppliesToDate handles parity, exact dates, and 2/2 shifts', () {
      const weeklyOdd = ClassScheduleItem(
        syncId: 'c1',
        dayOfWeek: 0,
        slotIndex: 0,
        title: 'Алгебра',
        parityRule: 'odd',
        updatedAt: '2026-12-14T00:00:00Z',
      );
      expect(
        RecurrenceService.classAppliesToDate(weeklyOdd, DateTime(2026, 12, 14), 'even'),
        isFalse,
      );
      expect(
        RecurrenceService.classAppliesToDate(weeklyOdd, DateTime(2026, 12, 21), 'odd'),
        isTrue,
      );

      const exactClass = ClassScheduleItem(
        syncId: 'c2',
        dayOfWeek: 0,
        slotIndex: 1,
        title: 'Коллоквиум',
        exactDateIso: '2026-12-16',
        updatedAt: '2026-12-14T00:00:00Z',
      );
      expect(
        RecurrenceService.classAppliesToDate(exactClass, DateTime(2026, 12, 16), 'even'),
        isTrue,
      );
      expect(
        RecurrenceService.classAppliesToDate(exactClass, DateTime(2026, 12, 14), 'even'),
        isFalse,
      );

      const shiftWork = ClassScheduleItem(
        syncId: 'c3',
        dayOfWeek: 0,
        slotIndex: 2,
        title: 'Смена',
        shiftAnchorIso: '2026-12-14',
        shiftWorkDays: 2,
        shiftOffDays: 2,
        updatedAt: '2026-12-14T00:00:00Z',
      );
      expect(RecurrenceService.classAppliesToDate(shiftWork, DateTime(2026, 12, 14), 'even'), isTrue);
      expect(RecurrenceService.classAppliesToDate(shiftWork, DateTime(2026, 12, 15), 'even'), isTrue);
      expect(RecurrenceService.classAppliesToDate(shiftWork, DateTime(2026, 12, 16), 'even'), isFalse);
      expect(RecurrenceService.classAppliesToDate(shiftWork, DateTime(2026, 12, 17), 'even'), isFalse);
      expect(RecurrenceService.classAppliesToDate(shiftWork, DateTime(2026, 12, 18), 'even'), isTrue);
    });

    test('nextUtcIso is strictly monotonic and compareIsoUtc parses offsets', () {
      final t1 = RecurrenceService.nextUtcIso('2099-01-01T00:00:00+00:00');
      final t2 = RecurrenceService.nextUtcIso(t1);
      expect(RecurrenceService.compareIsoUtc(t2, t1), greaterThan(0));
    });
  });
}
