// <copyright file="MasterSkillPlaces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Collections.Frozen;
using System.Globalization;

/// <summary>The places of the master skills in the tree of the client, for each class.</summary>
/// <remarks>The three roots have 36 places each and begin at 1, 37 and 73. Class 25 has two skills at place 37, as in the specification.</remarks>
internal static class MasterSkillPlaces
{
    // Each entry is the number of the skill and its place.
    private const string Shared =
        "300:1 301:4 302:6 303:7 304:8 305:9 306:10 307:11 308:12 309:14 310:15 311:16 312:17 313:18 314:22 315:23 316:24 317:25 318:26 319:27 320:28 325:37 " +
        "347:73 357:86 358:87 359:88 362:92 ";

    private const string Class3 =
        "334:51 338:55 341:59 366:96 367:98 368:99 369:100 370:102 371:106 372:103 374:29 375:30 377:34 378:41 379:42 380:43 381:45 382:46 383:47 384:48 385:49 " +
        "386:50 387:52 388:54 389:56 390:57 391:60 392:62 393:64 394:65 397:77 398:78 399:79 400:81 401:82 402:83 403:85 404:89 405:90 406:93 407:94 495:66 " +
        "497:70 ";

    private const string Class7 =
        "321:29 322:30 324:34 326:41 327:42 328:43 329:44 330:45 331:46 332:49 333:50 334:51 335:52 336:53 337:54 338:55 339:57 340:58 341:59 342:61 343:62 " +
        "344:66 345:65 346:70 348:77 349:78 350:79 351:80 352:81 353:82 354:83 355:84 356:85 360:89 361:90 363:93 364:94 366:96 367:98 368:99 369:100 370:102 " +
        "371:106 372:103 ";

    private const string Class11 =
        "334:52 338:56 341:60 366:96 367:98 368:99 369:100 370:102 371:106 372:103 409:29 410:30 411:59 412:34 413:41 414:43 415:44 416:45 417:46 418:47 419:48 " +
        "420:49 421:51 422:53 423:54 424:55 425:58 426:61 427:67 428:64 429:65 430:66 431:63 432:68 433:70 434:71 435:77 436:78 437:79 438:81 439:82 440:83 " +
        "441:89 442:90 443:94 ";

    private const string Class13 =
        "334:52 338:56 341:60 344:66 346:70 348:77 349:78 352:81 353:82 361:90 364:94 366:96 367:98 368:99 369:100 370:102 371:106 372:103 397:79 398:80 400:83 " +
        "401:84 405:89 407:93 476:30 478:34 479:41 480:42 481:43 482:44 483:45 484:46 485:48 486:49 487:50 488:51 489:55 490:54 491:59 492:57 493:62 494:61 " +
        "495:67 496:63 497:71 ";

    private const string Class17 =
        "334:52 338:56 341:60 361:91 364:95 366:94 367:99 368:100 369:98 370:103 371:107 372:104 505:30 506:31 507:34 508:41 509:42 510:43 511:46 512:47 513:48 " +
        "514:49 515:50 516:51 517:54 518:55 519:57 520:59 521:66 522:62 523:63 524:70 526:77 527:78 528:79 529:80 530:81 531:82 532:83 533:84 534:89 535:90 " +
        "536:93 538:97 539:101 ";

    private const string Class23 =
        "334:52 338:56 341:60 366:96 367:98 368:99 369:100 370:102 371:106 372:103 446:30 447:34 448:41 449:42 450:43 451:45 452:46 453:47 454:48 455:49 456:50 " +
        "457:53 458:55 459:61 460:58 461:66 462:63 463:70 465:77 466:78 467:81 468:82 469:85 470:89 471:90 472:93 473:94 ";

    private const string Class25 =
        "325:37 548:29 549:30 550:34 551:41 552:42 554:45 555:46 557:52 558:53 559:54 560:56 561:60 562:61 563:62 564:63 565:66 566:67 567:70 568:77 569:78 " +
        "571:81 572:82 573:85 578:1 579:4 580:6 581:7 582:8 583:9 584:10 585:11 586:12 587:14 588:15 589:16 590:17 591:18 592:22 593:23 594:24 595:25 596:26 " +
        "597:27 598:28 599:37 600:51 601:55 602:59 603:73 604:86 605:87 606:88 607:90 608:92 609:94 610:96 611:98 612:99 613:100 614:102 615:106 616:103 ";

    private static readonly FrozenDictionary<(int Class, int Skill), byte> Places = new[]
    {
        (3, Shared + Class3),
        (7, Shared + Class7),
        (11, Shared + Class11),
        (13, Shared + Class13),
        (17, Shared + Class17),
        (23, Shared + Class23),
        (25, Class25),
    }.SelectMany(x => x.Item2.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(entry => (Class: x.Item1, Entry: entry.Split(':'))))
        .ToFrozenDictionary(x => (x.Class, int.Parse(x.Entry[0], CultureInfo.InvariantCulture)), x => byte.Parse(x.Entry[1], CultureInfo.InvariantCulture));

    /// <summary>Gets the place of a skill.</summary>
    /// <param name="classNumber">The number of the class.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <returns>The place, or 0 if it has none.</returns>
    public static byte Get(int classNumber, int skillNumber) => Places.GetValueOrDefault((classNumber, skillNumber));
}
