// Reads the words in a photo or a scanned PDF with the reader that's part of macOS.  Nothing leaves this computer.
// Runs apart from Smart Ledger, so a strange file can't disturb your books.  Gives one line for each row of words.
//   osascript -l JavaScript read-receipt.js <file> [pdf]
ObjC.import('Foundation')
ObjC.import('AppKit')
ObjC.import('Quartz')
ObjC.import('Vision')

const options = () => $.NSDictionary.dictionary

function read(handler) {
  const request = $.VNRecognizeTextRequest.alloc.init
  // Accurate, and without guessing at words, which could change a number.
  request.recognitionLevel = 0
  request.usesLanguageCorrection = false
  if (!handler.performRequestsError($.NSArray.arrayWithObject(request), null)) throw new Error('The picture could not be read.')
  const found = request.results
  const words = []
  for (let i = 0; i < found.count; i++) {
    const one = found.objectAtIndex(i)
    const box = one.boundingBox
    // The reader counts up from the bottom of the page.
    words.push({ text: one.topCandidates(1).objectAtIndex(0).string.js, x: box.origin.x, middle: 1 - box.origin.y - box.size.height / 2, height: box.size.height })
  }
  words.sort((a, b) => a.middle - b.middle)
  // The reader splits a row where there's a gap, so put "Total" and its amount back together.
  const lines = []
  let row = []
  const average = (key) => row.reduce((sum, w) => sum + w[key], 0) / row.length
  const finish = () => { if (row.length) lines.push(row.sort((a, b) => a.x - b.x).map((w) => w.text).join(' ')); row = [] }
  for (const word of words) {
    if (row.length && Math.abs(average('middle') - word.middle) > Math.max(0.003, average('height') * 0.55)) finish()
    row.push(word)
  }
  finish()
  return lines
}

// A picture can have a see-through background, which the reader takes for black, like the words.
function onWhite(url) {
  const picture = $.CIImage.imageWithContentsOfURL(url)
  if (picture.isNil()) throw new Error('This picture could not be opened.')
  const white = $.CIImage.imageWithColor($.CIColor.colorWithRedGreenBlue(1, 1, 1)).imageByCroppingToRect(picture.extent)
  return $.VNImageRequestHandler.alloc.initWithCIImageOptions(picture.imageByCompositingOverImage(white), options())
}

function run(argv) {
  const url = $.NSURL.fileURLWithPath(argv[0])
  if (argv[1] !== 'pdf') {
    const words = read($.VNImageRequestHandler.alloc.initWithURLOptions(url, options()))
    return (words.length ? words : read(onWhite(url))).join('\n')
  }
  const document = $.PDFDocument.alloc.initWithURL(url)
  if (document.isNil()) throw new Error('This PDF could not be opened.')
  let lines = []
  for (let i = 0; i < Math.min(document.pageCount, 5); i++) {
    const page = document.pageAtIndex(i)
    const size = page.boundsForBox(0).size
    const scale = 2600 / Math.max(size.width, size.height)
    const picture = page.thumbnailOfSizeForBox($.NSMakeSize(size.width * scale, size.height * scale), 0)
    lines = lines.concat(read($.VNImageRequestHandler.alloc.initWithDataOptions(picture.TIFFRepresentation, options())))
  }
  return lines.join('\n')
}
